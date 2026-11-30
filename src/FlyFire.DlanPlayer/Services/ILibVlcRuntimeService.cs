using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

public interface ILibVlcRuntimeService
{
    Task<RuntimeStatus> EnsureRuntimeAsync(
        IProgress<int> progress,
        IProgress<string>? status = null,
        CancellationToken cancellationToken = default);

    RuntimeStatus GetStatus();
}
