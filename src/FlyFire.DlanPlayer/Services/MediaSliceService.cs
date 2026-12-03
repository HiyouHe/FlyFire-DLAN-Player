using System.Collections.Concurrent;
using System.IO;
using LibVLCSharp.Shared;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 用 libVLC 的流输出（sout）把本地文件从指定时间点转封装成 TS 临时文件。
/// 转封装是码流复制（不重新编码），速度远快于实时；生成的临时文件从目标时间点开始，
/// 渲染器从头播放即等于从本机当前进度开始，绕开设备对 HTTP 流 Seek 假 OK 的问题。
/// </summary>
public sealed class MediaSliceService : IMediaSliceService
{
    private static readonly object CoreLock = new();
    private static bool coreInitialized;
    private readonly ILibVlcRuntimeService runtime;
    private readonly ConcurrentDictionary<string, byte> generated = new(StringComparer.OrdinalIgnoreCase);

    public MediaSliceService(ILibVlcRuntimeService runtime)
    {
        this.runtime = runtime;
    }

    private static string SliceDirectory
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FlyFire DLAN Player", "cache", "slices");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>每段切片默认长度（秒）。整片复制是 4K 投屏卡死的根源，见 SliceAsync 注释。</summary>
    public const int DefaultWindowSeconds = 600;

    public async Task<string?> SliceAsync(
        string sourcePath,
        long startSeconds,
        int windowSeconds,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath) || startSeconds <= 0)
            return null;

        CleanupStaleSlices();

        // 只切一段：以前是从当前进度一直切到片尾，2 小时 4K 影片会写出 6~7 GB 临时文件、
        // 等 3 分钟以上，用户以为卡死，电视端也容易拉不动这么大一坨。现在只取窗口内的内容。
        windowSeconds = Math.Clamp(windowSeconds, 10, 3600);
        var stopSeconds = startSeconds + windowSeconds;

        var output = Path.Combine(SliceDirectory, $"slice_{Guid.NewGuid():N}.ts");
        CastLog.Write($"预切片开始：source={Path.GetFileName(sourcePath)} 起点={startSeconds}s 窗口={windowSeconds}s dst={output}");

        try
        {
            lock (CoreLock)
            {
                if (!coreInitialized)
                {
                    var library = runtime.GetStatus().LibraryPath;
                    var directory = string.IsNullOrWhiteSpace(library)
                        ? runtime.RuntimeDirectory
                        : Path.GetDirectoryName(library) ?? runtime.RuntimeDirectory;
                    Core.Initialize(directory);
                    coreInitialized = true;
                }
            }

            using var libVlc = new LibVLC("--no-video-title-show", "--vout=dummy", "--aout=dummy");
            using var media = new Media(libVlc, new Uri(sourcePath));
            // 起点：libVLC 会定位到最近关键帧；转封装为码流复制，速度远快于实时播放
            media.AddOption($":start-time={startSeconds}");
            media.AddOption($":stop-time={stopSeconds}");
            media.AddOption($":sout=#std{{access=file,mux=ts,dst={output}}}");

            using var player = new MediaPlayer(libVlc);
            var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            player.EndReached += (_, _) => completed.TrySetResult(true);
            player.EncounteredError += (_, _) => completed.TrySetResult(false);
            player.Media = media;

            // 进度回报：每 800ms 报一次已写字节，界面上能看到「已写 xx MB」，不再像卡死
            using var progressTimer = progress is null
                ? null
                : new Timer(_ =>
                {
                    try
                    {
                        var info = new FileInfo(output);
                        if (info.Exists)
                            progress.Report(info.Length);
                    }
                    catch
                    {
                        // 文件还没创建或正被写入，下一次再报
                    }
                }, null, 800, 800);

            if (!player.Play())
            {
                CastLog.Write("预切片失败：libVLC Play 返回 false");
                return null;
            }

            // 转封装超时：按片长估算但至少 30 秒，最多 5 分钟，避免大文件无限等待
            var probe = new FileInfo(sourcePath).Length;
            var timeout = TimeSpan.FromSeconds(Math.Clamp(probe / 1024 / 1024 / 8 + 30, 30, 300));
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);
            var finished = await Task.WhenAny(completed.Task, Task.Delay(timeout, timeoutCts.Token));
            if (finished != completed.Task)
            {
                CastLog.Write($"预切片超时（{timeout.TotalSeconds:F0}s），回退原文件 + Seek");
                player.Stop();
                TryDelete(output);
                return null;
            }

            var ok = await completed.Task;
            player.Stop();

            // libVLC 收到 EndReached 后还会把缓冲刷进文件：实测曾在「完成」之后文件又长了 700 MB，
            // 这时就投屏会把残缺的 TS 推给电视。等大小稳定（连续 4 次 400ms 不变，最多 6 秒）再返回。
            var lastSize = -1L;
            var sameCount = 0;
            for (var i = 0; i < 15 && sameCount < 4; i++)
            {
                await Task.Delay(400, CancellationToken.None);
                long size = 0;
                try { if (File.Exists(output)) size = new FileInfo(output).Length; }
                catch { }
                if (size == lastSize)
                {
                    sameCount++;
                }
                else
                {
                    sameCount = 0;
                    lastSize = size;
                }
            }

            if (!ok || !File.Exists(output) || new FileInfo(output).Length == 0)
            {
                CastLog.Write("预切片失败：输出文件不存在或为空，回退原文件 + Seek");
                TryDelete(output);
                return null;
            }

            generated[output] = 1;
            CastLog.Write($"预切片完成：{new FileInfo(output).Length / 1024 / 1024} MB，起点={startSeconds}s 窗口={windowSeconds}s");
            return output;
        }
        catch (Exception ex)
        {
            CastLog.Write($"预切片异常：{ex.Message}，回退原文件 + Seek");
            TryDelete(output);
            return null;
        }
    }

    /// <summary>
    /// 清理上一次运行（崩溃/断电/被结束进程）遗留的切片文件：
    /// 正常路径下 Release 会删掉，但进程没了就没人删，这些 TS 每个几百 MB 到几 GB，
    /// 会在 cache\slices 里静默堆满用户的 C 盘。只删本目录里的 slice_*.ts：
    /// 超过 30 分钟的必删；大于 1 GB 的只等 5 分钟（那是旧版本整片复制的产物）。
    /// </summary>
    public void CleanupStaleSlices()
    {
        try
        {
            var now = DateTime.UtcNow;
            foreach (var file in Directory.EnumerateFiles(SliceDirectory, "slice_*.ts"))
            {
                if (generated.ContainsKey(file))
                    continue;
                try
                {
                    var info = new FileInfo(file);
                    var age = now - info.LastWriteTimeUtc;
                    var expired = age > TimeSpan.FromMinutes(30) ||
                                  (info.Length > 1L * 1024 * 1024 * 1024 && age > TimeSpan.FromMinutes(5));
                    if (!expired)
                        continue;
                    var mb = info.Length / 1024 / 1024;
                    File.Delete(file);
                    CastLog.Write($"清理残留切片：{Path.GetFileName(file)}（{mb} MB）");
                }
                catch
                {
                    // 正被渲染器占用，下次再清
                }
            }
        }
        catch (Exception ex)
        {
            CastLog.Write($"清理残留切片失败（不影响投屏）：{ex.Message}");
        }
    }

    public void Release(string? slicePath)
    {
        if (string.IsNullOrWhiteSpace(slicePath))
            return;
        if (generated.TryRemove(slicePath, out _))
            TryDelete(slicePath);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
