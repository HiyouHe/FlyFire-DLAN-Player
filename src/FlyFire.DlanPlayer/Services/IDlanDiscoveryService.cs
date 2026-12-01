using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

public interface IDlanDiscoveryService
{
    Task<IReadOnlyList<DlanDevice>> DiscoverAsync(CancellationToken cancellationToken = default);

    /// <summary>按指定搜索窗口发现设备（投屏菜单用更短的窗口快速发现）。</summary>
    Task<IReadOnlyList<DlanDevice>> DiscoverAsync(TimeSpan searchWindow, CancellationToken cancellationToken = default);
}
