using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>DLNA AVTransport 投屏（把媒体 URL 推送到渲染设备播放）。</summary>
public interface ICastService
{
    /// <summary>把指定媒体投屏到目标设备。</summary>
    /// <param name="device">支持 AVTransport 的渲染设备</param>
    /// <param name="media">要投屏的媒体（需有可访问的网络地址）</param>
    Task CastAsync(DlanDevice device, MediaItem media, CancellationToken cancellationToken = default);
}
