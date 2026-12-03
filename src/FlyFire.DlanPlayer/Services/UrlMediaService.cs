using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 地址栏解析服务：
/// - 媒体直链（mp4/mkv/m3u8/ts 等）直接播放（libVLC 原生支持 HLS/M3U8）；
/// - 网页地址先交给随包附带的 yt-dlp 解析真实流地址（支持 B站等动态站点），
///   yt-dlp 失败时回退静态 HTML 正则提取（video/source 标签、m3u8/mp4 链接）。
/// - DASH 站点（视频/音频分离）返回主 URL + SlaveUrl，播放端用 :input-slave 加载音轨。
/// </summary>
public sealed class UrlMediaService : IUrlMediaService
{
    private readonly ILocalizationService loc;

    public UrlMediaService(ILocalizationService localization)
    {
        loc = localization;
    }

    // 可播放媒体扩展名（含 HLS）：命中即视为直链
    private static readonly string[] MediaExtensions =
    [
        ".mp4", ".m4v", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".ts", ".m3u8",
        ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a"
    ];

    private static readonly Regex MediaUrlRegex = new(
        "https?://[^\"'<>\\s\\\\]+?\\.(?:m3u8|mp4|m4v|mkv|avi|mov|wmv|flv|webm|ts|mp3|wav|flac|aac|ogg)(?:\\?[^\"'<>\\s\\\\]*)?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SrcAttrRegex = new(
        "(?:src|data-src|data-video|data-url)\\s*=\\s*[\"']([^\"']+)[\"']",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>yt-dlp.exe 位置：发布包在 tools 目录，开发运行时从源码 tools 回退。</summary>
    private static string YtdlpPath
    {
        get
        {
            var baseDir = AppContext.BaseDirectory;
            var candidates = new[]
            {
                Path.Combine(baseDir, "tools", "yt-dlp.exe"),
                Path.Combine(baseDir, "yt-dlp.exe"),
                Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "..", "tools", "yt-dlp.exe"))
            };
            return candidates.FirstOrDefault(File.Exists) ?? string.Empty;
        }
    }

    public async Task<IReadOnlyList<UrlMediaResult>> ResolveAsync(
        string input, CancellationToken cancellationToken = default)
    {
        var text = input?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
            return [];

        // 裸域名补全协议
        if (!text.Contains("://", StringComparison.Ordinal) &&
            (text.Contains('.', StringComparison.Ordinal) || text.StartsWith("www.", StringComparison.OrdinalIgnoreCase)))
            text = "https://" + text;

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return
            [
                new UrlMediaResult
                {
                    Message = loc.Get("UrlEnterHttp")
                }
            ];

        // 直链：扩展名命中
        var path = uri.AbsolutePath;
        var ext = Path.GetExtension(path);
        var isMediaExt = !string.IsNullOrWhiteSpace(ext) &&
            MediaExtensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase));

        if (isMediaExt)
            return [new UrlMediaResult { IsDirect = true, Title = Path.GetFileName(path), Url = text }];

        // 网页地址：先试 yt-dlp（支持动态站点），失败回退静态 HTML
        var ytdlp = await ResolveByYtdlpAsync(text, cancellationToken);
        if (ytdlp.Count > 0)
            return ytdlp;

        return await ResolveByHtmlAsync(uri, cancellationToken);
    }

    /// <summary>
    /// 调用 yt-dlp -g 拿真实流地址。输出一行=单流（可直接播），两行=DASH（视频+音频）。
    /// 失败返回空列表，由调用方回退静态提取。
    /// </summary>
    private async Task<IReadOnlyList<UrlMediaResult>> ResolveByYtdlpAsync(
        string url, CancellationToken cancellationToken)
    {
        var exe = YtdlpPath;
        if (string.IsNullOrWhiteSpace(exe))
            return [];

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                // bestvideo+bestaudio 优先； unavailable 时退回 best（单流）
                Arguments = $"--no-warnings --no-playlist -f \"bestvideo+bestaudio/best\" -g \"{url}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using var process = Process.Start(psi);
            if (process is null)
                return [];

            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return [];
            }

            var stdout = (await outputTask).Trim();
            var stderr = await errorTask;
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            {
                CastLog.Write($"yt-dlp 解析失败：{stderr.Trim().Split('\n').FirstOrDefault()}");
                return [];
            }

            var lines = stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => l.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                            l.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (lines.Length == 0)
                return [];

            var main = lines[0];
            var slave = lines.Length >= 2 ? lines[1] : string.Empty;
            var fileName = Path.GetFileName(new Uri(main).AbsolutePath);
            CastLog.Write($"yt-dlp 解析成功：{lines.Length} 路流（主={main.Split('?')[0]}）");
            return
            [
                new UrlMediaResult
                {
                    IsDirect = true,
                    Title = string.IsNullOrWhiteSpace(fileName) ? loc.Get("NetworkVideo") : fileName,
                    Url = main,
                    SlaveUrl = slave,
                    Source = "ytdlp"
                }
            ];
        }
        catch (Exception ex)
        {
            CastLog.Write($"yt-dlp 解析异常：{ex.Message}");
            return [];
        }
    }

    // 复用单个 HttpClient：以前每次解析网页都 new 一个再释放，地址栏频繁试用会把
    // 本地端口耗在 TIME_WAIT 上。直连（不走系统代理），与局域网媒体场景保持一致。
    private static readonly HttpClient HtmlClient = new(new SocketsHttpHandler
    {
        UseProxy = false,
        Proxy = null,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    private async Task<IReadOnlyList<UrlMediaResult>> ResolveByHtmlAsync(
        Uri uri, CancellationToken cancellationToken)
    {
        string html;
        try
        {
            using var pageRequest = new HttpRequestMessage(HttpMethod.Get, uri);
            pageRequest.Headers.TryAddWithoutValidation(
                "User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) FlyFire DLAN Player");
            using var pageResponse = await HtmlClient.SendAsync(pageRequest, cancellationToken);
            // SendAsync 不像 GetStringAsync 那样对非 2xx 抛异常：不显式校验的话，
            // 404/403 的错误页会被当成网页正文去匹配播放地址，用户只会看到"没找到地址"
            pageResponse.EnsureSuccessStatusCode();
            html = await pageResponse.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return [new UrlMediaResult { Message = loc.Get("FetchPageFail", ex.Message) }];
        }

        var found = new List<UrlMediaResult>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddCandidate(string raw, string? title = null)
        {
            var cleaned = System.Net.WebUtility.HtmlDecode(raw.Trim());
            if (!Uri.TryCreate(cleaned, UriKind.Absolute, out var abs))
            {
                if (Uri.TryCreate(uri, cleaned, out var resolved))
                    abs = resolved;
                else
                    return;
            }
            if (abs.Scheme != Uri.UriSchemeHttp && abs.Scheme != Uri.UriSchemeHttps)
                return;
            var url = abs.AbsoluteUri;
            if (!seen.Add(url))
                return;
            var name = string.IsNullOrWhiteSpace(title)
                ? Path.GetFileName(abs.AbsolutePath)
                : title;
            if (string.IsNullOrWhiteSpace(name))
                name = abs.Host;
            found.Add(new UrlMediaResult { IsDirect = true, Title = name, Url = url, Source = "html" });
        }

        foreach (Match m in MediaUrlRegex.Matches(html))
            AddCandidate(m.Value);

        foreach (Match m in SrcAttrRegex.Matches(html))
        {
            var raw = m.Groups[1].Value;
            var lower = raw.ToLowerInvariant();
            if (MediaExtensions.Any(e => lower.Contains(e, StringComparison.Ordinal)) ||
                lower.Contains("/video", StringComparison.Ordinal) ||
                lower.Contains("m3u8", StringComparison.Ordinal))
                AddCandidate(raw);
        }

        if (found.Count == 0)
            return [new UrlMediaResult { Message = loc.Get("NoPlayableInPage") }];

        return found;
    }

    public MediaItem ToMediaItem(UrlMediaResult result)
    {
        var uri = result.Url;
        var ext = Path.GetExtension(uri.Split('?')[0]);
        var mime = ext.ToLowerInvariant() switch
        {
            ".m3u8" => "application/x-mpegURL",
            ".mp4" or ".m4v" or ".m4s" => "video/mp4",
            ".mkv" => "video/x-matroska",
            ".avi" => "video/x-msvideo",
            ".mov" => "video/quicktime",
            ".webm" => "video/webm",
            ".ts" => "video/mp2t",
            ".mp3" => "audio/mpeg",
            _ => string.Empty
        };

        return new MediaItem
        {
            Name = string.IsNullOrWhiteSpace(result.Title) ? Path.GetFileName(uri) : result.Title,
            Meta = string.IsNullOrWhiteSpace(result.SlaveUrl) ? loc.Get("NetworkVideo") : loc.Get("NetworkVideoSeparate"),
            Source = result.Source == "ytdlp" ? "yt-dlp" : loc.Get("SourceAddressBar"),
            Uri = uri,
            SlaveUri = result.SlaveUrl,
            MimeType = mime
        };
    }
}
