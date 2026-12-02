using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.ViewModels;

/// <summary>
/// 「继续观看」列表项：把一条历史记录包成可直接绑定的展示对象。
/// 文案在构造时按当前语言算好，切换语言后由 ViewModel 重建整个集合。
/// </summary>
public sealed class ContinueWatchingItem(PlaybackHistoryEntry entry, string meta)
{
    public PlaybackHistoryEntry Entry { get; } = entry;

    public string Name => Entry.Name;

    /// <summary>「已看 44% · 01:13:03 / 02:43:08 · 剩 01:30:05」这类摘要。</summary>
    public string Meta { get; } = meta;

    public int ProgressPercent => Entry.ProgressPercent;

    public string Uri => Entry.Uri;

    public bool IsNetworkUri => Uri.Contains("://", StringComparison.Ordinal);
}
