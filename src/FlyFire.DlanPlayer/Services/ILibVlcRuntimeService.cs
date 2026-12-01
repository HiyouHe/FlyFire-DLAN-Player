using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

public interface ILibVlcRuntimeService
{
    Task<RuntimeStatus> EnsureRuntimeAsync(
        IProgress<int> progress,
        IProgress<string>? status = null,
        CancellationToken cancellationToken = default);

    RuntimeStatus GetStatus();

    /// <summary>libVLC 运行时所在目录（供预切片等独立 LibVLC 实例初始化使用）。</summary>
    string RuntimeDirectory { get; }
}
