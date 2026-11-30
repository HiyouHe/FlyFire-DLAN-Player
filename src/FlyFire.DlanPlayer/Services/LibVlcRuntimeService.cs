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

    private static readonly (string Url, string Label)[] DownloadSources =
    [
        ("https://mirrors.huaweicloud.com/videolan/vlc/3.0.21/win64/vlc-3.0.21-win64.zip", "华为云镜像（国内）"),
        ("https://mirrors.aliyun.com/videolan/vlc/3.0.21/win64/vlc-3.0.21-win64.zip", "阿里云镜像（国内）"),
        ("https://get.videolan.org/vlc/3.0.21/win64/vlc-3.0.21-win64.zip", "VideoLAN 官方 CDN（国外）"),
        ("https://download.videolan.org/pub/videolan/vlc/3.0.21/win64/vlc-3.0.21-win64.zip", "VideoLAN 官方源（国外）")
    ];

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

        progress.Report(0);
        Directory.CreateDirectory(RuntimeDirectory);

        var sources = await RankSourcesAsync(status, cancellationToken);
        Exception? lastError = null;

        foreach (var source in sources)
        {
            var tempZip = Path.Combine(
                Path.GetTempPath(), $"flyfire-libvlc-{Version}-{Guid.NewGuid():N}.zip");
            status?.Report($"正在从 {source.Label} 下载 libVLC 运行时…");

            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
                using var response = await client.GetAsync(
                    source.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();

                var total = response.Content.Headers.ContentLength ?? 0;
                if (total > 0 && total < MinimumPackageSize)
                    throw new InvalidDataException($"下载文件大小异常（{total / 1024 / 1024} MB），尝试下一个源。");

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

                status?.Report("下载完成，正在校验文件完整性…");
                progress.Report(100);
                await VerifyAsync(tempZip, cancellationToken);

                status?.Report("校验通过，正在解压播放组件…");
                foreach (var entry in Directory.GetFileSystemEntries(RuntimeDirectory))
                {
                    if (Directory.Exists(entry))
                        Directory.Delete(entry, true);
                    else
                        File.Delete(entry);
                }

                ZipFile.ExtractToDirectory(tempZip, RuntimeDirectory, overwriteFiles: true);
                File.Delete(tempZip);

                var ready = GetStatus();
                if (!ready.IsReady)
                    throw new InvalidDataException("解压完成但未找到 libvlc.dll。");

                status?.Report("播放组件已就绪");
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
                status?.Report($"{source.Label} 下载失败，正在切换下一个源…");
            }
        }

        return new RuntimeStatus
        {
            IsReady = false,
            Version = Version,
            Directory = RuntimeDirectory,
            LibraryPath = string.Empty,
            Error = lastError?.Message ?? "所有下载源均不可用，请检查网络后重试。"
        };
    }

    private static async Task<IReadOnlyList<(string Url, string Label)>> RankSourcesAsync(
        IProgress<string>? status, CancellationToken cancellationToken)
    {
        status?.Report("正在测试下载线路，自动选择最快的源…");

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

        return Directory
            .EnumerateFiles(RuntimeDirectory, "libvlc.dll", SearchOption.AllDirectories)
            .FirstOrDefault();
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
