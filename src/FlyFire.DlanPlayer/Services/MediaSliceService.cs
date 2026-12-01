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

    public async Task<string?> SliceAsync(string sourcePath, long startSeconds, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath) || startSeconds <= 0)
            return null;

        var output = Path.Combine(SliceDirectory, $"slice_{Guid.NewGuid():N}.ts");
        CastLog.Write($"预切片开始：source={Path.GetFileName(sourcePath)} 起点={startSeconds}s dst={output}");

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
            media.AddOption($":sout=#std{{access=file,mux=ts,dst={output}}}");

            using var player = new MediaPlayer(libVlc);
            var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            player.EndReached += (_, _) => completed.TrySetResult(true);
            player.EncounteredError += (_, _) => completed.TrySetResult(false);
            player.Media = media;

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
            if (!ok || !File.Exists(output) || new FileInfo(output).Length == 0)
            {
                CastLog.Write("预切片失败：输出文件不存在或为空，回退原文件 + Seek");
                TryDelete(output);
                return null;
            }

            generated[output] = 1;
            CastLog.Write($"预切片完成：{new FileInfo(output).Length / 1024 / 1024} MB，起点={startSeconds}s");
            return output;
        }
        catch (Exception ex)
        {
            CastLog.Write($"预切片异常：{ex.Message}，回退原文件 + Seek");
            TryDelete(output);
            return null;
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
