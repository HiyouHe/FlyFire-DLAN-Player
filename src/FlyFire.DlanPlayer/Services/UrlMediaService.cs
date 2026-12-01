using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 地址栏解析服务：
/// - 媒体直链（mp4/mkv/m3u8/ts 等，或带 video/ 内容类型）直接播放（libVLC 原生支持 HLS/M3U8）；
/// - 网页地址抓取 HTML，从 video/source 标签、m3u8/mp4 链接、JSON 中的 url 字段提取候选视频，
///   去重后按出现顺序返回供用户选择。
/// </summary>
public sealed class UrlMediaService : IUrlMediaService
{
    // 可播放媒体扩展名（含 HLS）：命中即视为直链
    private static readonly string[] MediaExtensions =
    [
        ".mp4", ".m4v", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".webm", ".ts", ".m3u8",
        ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a"
    ];

    // m3u8/mp4 等直链（可能带查询串）；以及 <video>/<source src>、JSON url 字段
    private static readonly Regex MediaUrlRegex = new(
        "https?://[^\"'<>\\s\\\\]+?\\.(?:m3u8|mp4|m4v|mkv|avi|mov|wmv|flv|webm|ts|mp3|wav|flac|aac|ogg)(?:\\?[^\"'<>\\s\\\\]*)?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SrcAttrRegex = new(
        "(?:src|data-src|data-video|data-url)\\s*=\\s*[\"']([^\"']+)[\"']",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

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
                    Message = "请输入 http(s) 地址；本地文件请用「打开本地文件」。"
                }
            ];

        // 直链：扩展名命中
        var path = uri.AbsolutePath;
        var ext = Path.GetExtension(path);
        var isMediaExt = !string.IsNullOrWhiteSpace(ext) &&
            MediaExtensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase));

        if (isMediaExt)
            return [new UrlMediaResult { IsDirect = true, Title = Path.GetFileName(path), Url = text }];

        // 网页：抓取 HTML 并提取视频候选
        string html;
        try
        {
            using var client = new HttpClient(new HttpClientHandler { UseProxy = false, Proxy = null })
            {
                Timeout = TimeSpan.FromSeconds(20)
            };
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) FlyFire DLAN Player");
            html = await client.GetStringAsync(uri, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return [new UrlMediaResult { Message = $"无法抓取页面：{ex.Message}" }];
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
            found.Add(new UrlMediaResult { IsDirect = true, Title = name, Url = url });
        }

        foreach (Match m in MediaUrlRegex.Matches(html))
            AddCandidate(m.Value);

        foreach (Match m in SrcAttrRegex.Matches(html))
        {
            var raw = m.Groups[1].Value;
            // 只保留看起来是媒体地址的 src，避免把 js/css/图片混入
            var lower = raw.ToLowerInvariant();
            if (MediaExtensions.Any(e => lower.Contains(e, StringComparison.Ordinal)) ||
                lower.Contains("/video", StringComparison.Ordinal) ||
                lower.Contains("m3u8", StringComparison.Ordinal))
                AddCandidate(raw);
        }

        if (found.Count == 0)
            return [new UrlMediaResult { Message = "页面中未发现可播放的视频地址（支持 m3u8/mp4 等直链）。" }];

        return found;
    }

    public MediaItem ToMediaItem(UrlMediaResult result)
    {
        var uri = result.Url;
        var ext = Path.GetExtension(uri.Split('?')[0]);
        var mime = ext.ToLowerInvariant() switch
        {
            ".m3u8" => "application/x-mpegURL",
            ".mp4" or ".m4v" => "video/mp4",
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
            Meta = mime.StartsWith("audio/", StringComparison.Ordinal) ? "网络音频" : "网络视频",
            Source = "地址栏",
            Uri = uri,
            MimeType = mime
        };
    }
}
