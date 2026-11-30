using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

public interface IDlanDiscoveryService
{
    Task<IReadOnlyList<DlanDevice>> DiscoverAsync(CancellationToken cancellationToken = default);
}
