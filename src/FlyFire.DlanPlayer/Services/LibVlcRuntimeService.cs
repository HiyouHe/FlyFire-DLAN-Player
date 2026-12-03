using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// libVLC 运行时下载、校验与解压。
/// 安装包不附带播放内核；首次运行并发探测多个国内外官方/镜像源，选最快线路下载，
/// 失败自动切换下一源；每个源下载后都用固定 SHA256 校验，确保内容一致。
/// </summary>
public sealed class LibVlcRuntimeService : ILibVlcRuntimeService
{
    private const string Version = "3.0.21";
    private const string ExpectedSha256 =
        "a0b7ec02b50adf6417eed014fb8df50af39690505a4225b85b3dc2ed17d14843";
    private const long MinimumPackageSize = 60L * 1024 * 1024;

    private static readonly (string Url, string LabelKey, string LabelFallback)[] DownloadSources =
    [
        ("https://mirrors.huaweicloud.com/videolan/vlc/3.0.21/win64/vlc-3.0.21-win64.zip", "RtSourceHuawei", "华为云镜像（国内）"),
        ("https://mirrors.aliyun.com/videolan/vlc/3.0.21/win64/vlc-3.0.21-win64.zip", "RtSourceAliyun", "阿里云镜像（国内）"),
        ("https://get.videolan.org/vlc/3.0.21/win64/vlc-3.0.21-win64.zip", "RtSourceCdn", "VideoLAN 官方 CDN（国外）"),
        ("https://download.videolan.org/pub/videolan/vlc/3.0.21/win64/vlc-3.0.21-win64.zip", "RtSourceOfficial", "VideoLAN 官方源（国外）")
    ];

    private readonly ILocalizationService loc;

    public LibVlcRuntimeService(ILocalizationService localization)
    {
        loc = localization;
    }

    /// <summary>当前下载源显示名；由本地化服务按当前语言解析。</summary>
    public string? ActiveSourceLabel { get; private set; }

    private string SourceLabel((string Url, string LabelKey, string LabelFallback) source) =>
        loc.Get(source.LabelKey);

    public string RuntimeDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FlyFire DLAN Player", "runtime", "libvlc", Version);

    public RuntimeStatus GetStatus()
    {
        var dll = FindLibrary();
        return new RuntimeStatus
        {
            IsReady = dll is not null,
            Version = Version,
            Directory = RuntimeDirectory,
            LibraryPath = dll ?? string.Empty,
            Error = string.Empty
        };
    }

    public async Task<RuntimeStatus> EnsureRuntimeAsync(
        IProgress<int> progress,
        IProgress<string>? status = null,
        CancellationToken cancellationToken = default)
    {
        var existing = GetStatus();
        if (existing.IsReady)
            return existing;

        RecoverInterruptedSwap();
        existing = GetStatus();
        if (existing.IsReady)
            return existing;

        progress.Report(0);
        Directory.CreateDirectory(RuntimeDirectory);

        var sources = await RankSourcesAsync(status, cancellationToken);
        Exception? lastError = null;

        foreach (var source in sources)
        {
            var tempZip = Path.Combine(
                Path.GetTempPath(), $"flyfire-libvlc-{Version}-{Guid.NewGuid():N}.zip");
            ActiveSourceLabel = SourceLabel(source);
            status?.Report(loc.Get("RtDownloading", ActiveSourceLabel));

            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
                using var response = await client.GetAsync(
                    source.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();

                var total = response.Content.Headers.ContentLength ?? 0;
                if (total > 0 && total < MinimumPackageSize)
                    throw new InvalidDataException(loc.Get("RtSizeAbnormal", total / 1024 / 1024));

                await using (var download = await response.Content.ReadAsStreamAsync(cancellationToken))
                await using (var target = File.Create(tempZip))
                {
                    var buffer = new byte[81920];
                    long readTotal = 0;
                    int read;
                    while ((read = await download.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        readTotal += read;
                        if (total > 0)
                            progress.Report((int)Math.Min(100, readTotal * 100 / total));
                    }
                }

                status?.Report(loc.Get("RtVerifying"));
                progress.Report(100);
                await VerifyAsync(tempZip, cancellationToken);

                status?.Report(loc.Get("RtExtracting"));

                // 解压到 staging 再整体换上，绝不"先清空现役目录再解压"：
                // 后者在解压中途失败（磁盘满、杀软锁文件、压缩包损坏）时会把原本可用的运行时毁掉，
                // 用户表现为"程序突然什么视频都打不开"，还得重新走一次几十 MB 下载。
                var staging = RuntimeDirectory + ".staging";
                var backup = RuntimeDirectory + ".old";
                TryDeleteDirectory(staging);
                try
                {
                    // 运行时有几十 MB / 上万个文件，同步解压会占住调用线程；
                    // 这条链路是从 UI 线程 await 下来的，同步解压期间窗口会"未响应"，
                    // 用户会以为程序挂了并强行结束——那正好落在替换的中途。
                    await Task.Run(
                        () => ZipFile.ExtractToDirectory(tempZip, staging, overwriteFiles: true),
                        cancellationToken);
                    if (FindLibraryIn(staging) is null)
                        throw new InvalidDataException(loc.Get("RtNoDll"));

                    TryDeleteDirectory(backup);
                    if (Directory.Exists(RuntimeDirectory))
                        Directory.Move(RuntimeDirectory, backup);
                    Directory.Move(staging, RuntimeDirectory);
                    TryDeleteDirectory(backup);
                }
                finally
                {
                    TryDeleteDirectory(staging);
                }

                File.Delete(tempZip);

                var ready = GetStatus();
                if (!ready.IsReady)
                    throw new InvalidDataException(loc.Get("RtNoDll"));

                status?.Report(loc.Get("RtReady"));
                return ready;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                TryDelete(tempZip);
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
                TryDelete(tempZip);
                status?.Report(loc.Get("RtSourceFail", SourceLabel(source)));
            }
        }

        return new RuntimeStatus
        {
            IsReady = false,
            Version = Version,
            Directory = RuntimeDirectory,
            LibraryPath = string.Empty,
            Error = lastError?.Message ?? loc.Get("RtAllFail")
        };
    }

    private async Task<IReadOnlyList<(string Url, string LabelKey, string LabelFallback)>> RankSourcesAsync(
        IProgress<string>? status, CancellationToken cancellationToken)
    {
        status?.Report(loc.Get("RtTesting"));

        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        var probes = DownloadSources.Select(async source =>
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Head, source.Url);
                using var response = await client.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                return (Source: source, Latency: response.IsSuccessStatusCode
                    ? stopwatch.Elapsed.TotalMilliseconds
                    : double.MaxValue);
            }
            catch
            {
                return (Source: source, Latency: double.MaxValue);
            }
        });

        var results = await Task.WhenAll(probes);
        var ranked = results
            .Where(result => result.Latency < double.MaxValue)
            .OrderBy(result => result.Latency)
            .Select(result => result.Source)
            .ToList();

        // 探测失败的源仍保留在末尾，确保网络环境变化时仍有机会下载成功。
        foreach (var source in DownloadSources)
        {
            if (!ranked.Contains(source))
                ranked.Add(source);
        }

        return ranked;
    }

    private static async Task VerifyAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        var actual = Convert.ToHexString(hash).ToLowerInvariant();
        if (!string.Equals(actual, ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{Path.GetFileName(path)} 校验失败：期望 {ExpectedSha256}，实际 {actual}");
    }

    private string? FindLibrary()
    {
        if (!Directory.Exists(RuntimeDirectory))
            return null;

        return FindLibraryIn(RuntimeDirectory);
    }

    private static string? FindLibraryIn(string directory)
    {
        if (!Directory.Exists(directory))
            return null;

        try
        {
            return Directory
                .EnumerateFiles(directory, "libvlc.dll", SearchOption.AllDirectories)
                .FirstOrDefault();
        }
        catch (Exception ex)
        {
            AppLog.Write($"枚举 libvlc.dll 失败（{directory}）：{ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 处理上一次"staging → 现役目录"替换被中断后留下的残局：
    /// 现役目录不在而 .old 里还有可用运行时，就先把它搬回来（那是唯一能用的一份），
    /// 否则清理掉 .old/.staging，避免几十 MB 垃圾长期占着盘。
    /// </summary>
    private void RecoverInterruptedSwap()
    {
        var staging = RuntimeDirectory + ".staging";
        var backup = RuntimeDirectory + ".old";
        TryDeleteDirectory(staging);

        if (Directory.Exists(RuntimeDirectory))
        {
            TryDeleteDirectory(backup);
            return;
        }

        if (FindLibraryIn(backup) is null)
        {
            TryDeleteDirectory(backup);
            return;
        }

        try
        {
            Directory.Move(backup, RuntimeDirectory);
            AppLog.Write("恢复上次中断的运行时替换：已从 .old 还原 libvlc 运行时");
        }
        catch (Exception ex)
        {
            AppLog.Write($"还原 .old 运行时失败（将重新下载）：{ex.Message}");
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception ex)
        {
            // 目录被占用（上一实例残留句柄）时留到下次清理
            AppLog.Write($"清理目录失败（{path}）：{ex.Message}");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // 清理失败不影响错误上报。
        }
    }
}
