using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>地址栏解析结果：直链或网页中提取到的候选视频。</summary>
public sealed class UrlMediaResult
{
    public bool IsDirect { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    /// <summary>分离音轨地址（DASH 视频流的配套音频），libVLC 以 :input-slave 加载。</summary>
    public string SlaveUrl { get; init; } = string.Empty;
    /// <summary>解析来源：direct=直链，ytdlp=yt-dlp 解析，html=静态页面提取。</summary>
    public string Source { get; init; } = "direct";
    public string Message { get; init; } = string.Empty;
}

public interface IUrlMediaService
{
    /// <summary>
    /// 解析用户输入：媒体直链（含 m3u8）直接返回 IsDirect；网页地址抓取页面中的视频源，
    /// 返回候选列表（可多项）。网络请求失败时返回带 Message 的非直链结果。
    /// </summary>
    Task<IReadOnlyList<UrlMediaResult>> ResolveAsync(
        string input, CancellationToken cancellationToken = default);

    /// <summary>把解析结果转成可播放的媒体项。</summary>
    MediaItem ToMediaItem(UrlMediaResult result);
}
