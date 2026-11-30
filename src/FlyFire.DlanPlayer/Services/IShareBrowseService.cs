using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

public interface IShareBrowseService
{
    Task<IReadOnlyList<MediaItem>> GetSharesAsync(
        DlanDevice device, string objectId = "0", CancellationToken cancellationToken = default);
}
