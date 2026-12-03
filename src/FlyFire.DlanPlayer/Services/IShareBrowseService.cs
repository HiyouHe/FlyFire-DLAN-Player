using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// DLNA ContentDirectory Browse 返回的一页结果。
/// TotalMatches 取自设备的 SOAP 响应，用于判断还有没有下一页；
/// 设备不返回该字段时为 0，调用方按「本页为空即结束」收尾。
/// </summary>
public sealed record ShareBrowsePage(IReadOnlyList<MediaItem> Items, int TotalMatches);

public interface IShareBrowseService
{
    Task<ShareBrowsePage> GetSharesAsync(
        DlanDevice device,
        string objectId = "0",
        int startingIndex = 0,
        CancellationToken cancellationToken = default);
}
