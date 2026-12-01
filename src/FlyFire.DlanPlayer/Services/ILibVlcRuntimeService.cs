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

    /// <summary>当前正在使用的下载源显示名（供 UI 显示进度，避免从本地化后的状态文案中反解）。</summary>
    string? ActiveSourceLabel { get; }
}
