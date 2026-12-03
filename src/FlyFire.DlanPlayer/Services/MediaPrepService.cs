using System.IO;
using System.Security.Cryptography;
using System.Text;
using LibVLCSharp.Shared;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 整片投屏的素材准备：
/// 1) 绝大多数容器（MP4 且 moov 在前、MKV、TS、MOV、WEBM、AVI 等）直接投原文件，零准备；
/// 2) 只有「moov 在尾的 MP4」才重封装成 TS——这种文件电视要下完整部才能起播，本来就是坏的；
///    其他容器如果重封装成 TS，虽然能顺序播，但 TS 没有索引，Seek 会失效（实测：同一部
///    MKV H.265 直投，Seek 216s 电视读回 217s；重封装成 TS 后 Seek 216s，电视回读对、
///    实际却从片头播），所以能直投的一律直投。
/// 以前每 10 分钟切一段会不断制造边界中断，整片投出去后由电视自己播到底，本程序只当遥控器。
/// </summary>
public sealed class MediaPrepService : IMediaPrepService
{
    private static readonly object CoreLock = new();
    private static bool coreInitialized;
    private readonly ILibVlcRuntimeService runtime;
    private readonly SemaphoreSlim gate = new(1, 1);

    public MediaPrepService(ILibVlcRuntimeService runtime)
    {
        this.runtime = runtime;
    }

    private static string CacheDirectory
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FlyFire DLAN Player", "cache", "cast");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public async Task<CastPreparedMedia?> PrepareWholeAsync(
        string sourcePath, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return null;

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var ext = Path.GetExtension(sourcePath).ToLowerInvariant();

            // 直投优先。实测同一部 H.265 MKV：直投原文件，Seek 216s 电视读回 217s、画面同步跳；
            // 重封装成 TS 后，Seek 虽然回读正确，电视实际从片头重播（TS 没有时间索引，跳不了）。
            // 所以除「moov 在尾的 MP4」外全部直投，重封装只留给那种必须下完整部才能起播的文件。
            if (ext is ".mp4" or ".m4v" or ".mov" && !HasMoovBeforeMdat(sourcePath))
            {
                CastLog.Write($"整片直投：MP4 的 moov 在尾部，需整片重封装（{Path.GetFileName(sourcePath)}）");
                return await RepackWholeAsync(sourcePath, progress, cancellationToken).ConfigureAwait(false);
            }

            CastLog.Write($"整片直投：原文件直接共享（{Path.GetFileName(sourcePath)}，{ext}）");
            return new CastPreparedMedia(sourcePath, CastPrepKind.Direct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            CastLog.Write($"整片准备异常：{ex.GetType().Name}: {ex.Message}");
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<CastPreparedMedia?> RepackWholeAsync(
        string sourcePath, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        CleanupStale();

        var info = new FileInfo(sourcePath);
        var sourceBytes = info.Length;
        if (sourceBytes <= 0)
            return null;

        // 空间检查：重封装是 1:1 体积，留 5% 余量；不够就直接回退分段模式，别把用户的盘写满
        var free = GetFreeSpace(CacheDirectory);
        if (free > 0 && free < (long)(sourceBytes * 1.05))
        {
            CastLog.Write($"整片重封装放弃：剩余空间 {free / 1024 / 1024} MB 不足（需要约 {sourceBytes / 1024 / 1024} MB）");
            return null;
        }

        var key = BuildKey(info);
        var output = Path.Combine(CacheDirectory, $"whole_{key}.ts");
        var doneMarker = output + ".done";

        // 已经有成品直接复用（同一文件重投不用再等几分钟）
        if (File.Exists(output) && File.Exists(doneMarker) && new FileInfo(output).Length > 0)
        {
            CastLog.Write($"整片重封装复用缓存：{Path.GetFileName(output)}（{new FileInfo(output).Length / 1024 / 1024} MB）");
            progress?.Report(1);
            return new CastPreparedMedia(output, CastPrepKind.Repacked);
        }

        TryDelete(output);
        TryDelete(doneMarker);

        CastLog.Write($"整片重封装开始：source={Path.GetFileName(sourcePath)} 大小={sourceBytes / 1024 / 1024} MB dst={Path.GetFileName(output)}");
        var started = DateTime.UtcNow;

        try
        {
            InitializeCore();

            using var libVlc = new LibVLC("--no-video-title-show", "--vout=dummy", "--aout=dummy");
            using var media = new Media(libVlc, new Uri(sourcePath));
            // 整片码流复制，mp4 的 moov/关键帧信息由 TS 自己承载；电视从头播到片尾
            media.AddOption($":sout=#std{{access=file,mux=ts,dst={output}}}");

            using var player = new MediaPlayer(libVlc);
            var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            player.EndReached += (_, _) => completed.TrySetResult(true);
            player.EncounteredError += (_, _) => completed.TrySetResult(false);
            player.Media = media;

            using var progressTimer = progress is null
                ? null
                : new Timer(_ =>
                {
                    try
                    {
                        var written = File.Exists(output) ? new FileInfo(output).Length : 0;
                        progress.Report(Math.Clamp((double)written / sourceBytes, 0, 1));
                    }
                    catch
                    {
                        // 文件正被写入，下一轮再报
                    }
                }, null, 1000, 1000);

            if (!player.Play())
            {
                CastLog.Write("整片重封装失败：libVLC Play 返回 false");
                return null;
            }

            // 超时：按「每秒约 6 MB 的写盘速度」估，最少 2 分钟、最多 30 分钟
            var timeoutSeconds = Math.Clamp(sourceBytes / 1024 / 1024 / 6 + 90, 120, 1800);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var finished = await Task.WhenAny(
                completed.Task, Task.Delay(TimeSpan.FromSeconds(timeoutSeconds), timeoutCts.Token)).ConfigureAwait(false);
            if (finished != completed.Task)
            {
                CastLog.Write($"整片重封装超时（{timeoutSeconds}s），回退分段模式");
                player.Stop();
                TryDelete(output);
                return null;
            }

            var ok = await completed.Task.ConfigureAwait(false);
            player.Stop();

            // 与切片同理：EndReached 之后缓冲还会继续落盘，必须等体积稳定再交付
            await WaitSizeStableAsync(output).ConfigureAwait(false);

            if (!ok || !File.Exists(output) || new FileInfo(output).Length == 0)
            {
                CastLog.Write("整片重封装失败：输出为空");
                TryDelete(output);
                return null;
            }

            File.WriteAllText(doneMarker, DateTime.UtcNow.ToString("O"));
            var outMb = new FileInfo(output).Length / 1024 / 1024;
            CastLog.Write($"整片重封装完成：{outMb} MB，耗时 {(DateTime.UtcNow - started).TotalSeconds:F0}s");
            progress?.Report(1);
            return new CastPreparedMedia(output, CastPrepKind.Repacked);
        }
        catch (OperationCanceledException)
        {
            TryDelete(output);
            throw;
        }
        catch (Exception ex)
        {
            CastLog.Write($"整片重封装异常：{ex.GetType().Name}: {ex.Message}");
            TryDelete(output);
            return null;
        }
    }

    private static async Task WaitSizeStableAsync(string path)
    {
        var lastSize = -1L;
        var sameCount = 0;
        for (var i = 0; i < 20 && sameCount < 4; i++)
        {
            await Task.Delay(400).ConfigureAwait(false);
            long size = 0;
            try { if (File.Exists(path)) size = new FileInfo(path).Length; } catch { }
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
    }

    /// <summary>moov 是否在 mdat 之前（faststart）。只读文件头部 4 MB，几十毫秒。</summary>
    private static bool HasMoovBeforeMdat(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var length = (int)Math.Min(fs.Length, 4 * 1024 * 1024);
            if (length < 8)
                return false;
            var buffer = new byte[length];
            var read = 0;
            while (read < length)
            {
                var n = fs.Read(buffer, read, length - read);
                if (n <= 0)
                    break;
                read += n;
            }
            var moov = IndexOf(buffer, read, "moov");
            var mdat = IndexOf(buffer, read, "mdat");
            if (moov < 0)
                return false;
            return mdat < 0 || moov < mdat;
        }
        catch
        {
            // 读不了头部就当需要重封装，走安全路径
            return false;
        }
    }

    private static int IndexOf(byte[] haystack, int count, string ascii)
    {
        var needle = Encoding.ASCII.GetBytes(ascii);
        for (var i = 0; i <= count - needle.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }
            if (match)
                return i;
        }
        return -1;
    }

    private static string BuildKey(FileInfo info)
    {
        // 路径 + 大小 + 修改时间：换片/改片都会得到新 key，旧缓存由过期清理回收
        var seed = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        return Convert.ToHexString(hash, 0, 16).ToLowerInvariant();
    }

    private static long GetFreeSpace(string path)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace;
        }
        catch
        {
            return 0;
        }
    }

    private void InitializeCore()
    {
        lock (CoreLock)
        {
            if (coreInitialized)
                return;
            var library = runtime.GetStatus().LibraryPath;
            var directory = string.IsNullOrWhiteSpace(library)
                ? runtime.RuntimeDirectory
                : Path.GetDirectoryName(library) ?? runtime.RuntimeDirectory;
            Core.Initialize(directory);
            coreInitialized = true;
        }
    }

    /// <summary>
    /// 清理重封装缓存：没有 .done 的半成品超过 1 小时必删；
    /// 成品超过 3 天删（用户不投同一部片子时不会长期占着几 GB），最老的先删。
    /// </summary>
    public void CleanupStale()
    {
        try
        {
            var now = DateTime.UtcNow;
            foreach (var file in Directory.EnumerateFiles(CacheDirectory, "whole_*.ts*"))
            {
                try
                {
                    if (file.EndsWith(".done", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var info = new FileInfo(file);
                    var age = now - info.LastWriteTimeUtc;
                    var hasMarker = File.Exists(file + ".done");
                    var expired = hasMarker ? age > TimeSpan.FromDays(3) : age > TimeSpan.FromHours(1);
                    if (!expired)
                        continue;
                    var mb = info.Length / 1024 / 1024;
                    File.Delete(file);
                    TryDelete(file + ".done");
                    CastLog.Write($"清理整片缓存：{Path.GetFileName(file)}（{mb} MB，{(hasMarker ? "成品过期" : "半成品")}）");
                }
                catch
                {
                    // 正被电视占用，下次再清
                }
            }
        }
        catch (Exception ex)
        {
            CastLog.Write($"清理整片缓存失败（不影响投屏）：{ex.Message}");
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
