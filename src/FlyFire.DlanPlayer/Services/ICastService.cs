using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>DLNA AVTransport 投屏（把媒体 URL 推送到渲染设备播放）。</summary>
public interface ICastService
{
    /// <summary>把媒体投屏到设备，并可选把起点对齐到本地当前进度（秒）。</summary>
    Task CastAsync(DlanDevice device, MediaItem media, long startSeconds = 0,
        CancellationToken cancellationToken = default);

    /// <summary>按相对时间跳转（用户拖动进度条时同步一次）。</summary>
    Task SeekAsync(DlanDevice device, long seconds, CancellationToken cancellationToken = default);

    /// <summary>暂停渲染端。</summary>
    Task PauseAsync(DlanDevice device, CancellationToken cancellationToken = default);

    /// <summary>继续播放渲染端。</summary>
    Task PlayAsync(DlanDevice device, CancellationToken cancellationToken = default);

    /// <summary>停止渲染端播放。</summary>
    Task StopAsync(DlanDevice device, CancellationToken cancellationToken = default);

    /// <summary>
    /// 停止并清空渲染端当前媒体：Stop → ClearQueue → 空 URI / 空元数据。
    /// 各步独立容错，某台设备不支持的步骤会被跳过并记录，不影响其余步骤。
    /// </summary>
    Task StopAndClearAsync(DlanDevice device, CancellationToken cancellationToken = default);

    /// <summary>读取渲染端当前播放位置（秒）；设备不支持或解析失败时返回 null。</summary>
    Task<long?> GetPositionSecondsAsync(DlanDevice device, CancellationToken cancellationToken = default);

    /// <summary>
    /// 读取渲染端当前媒体的总时长（秒）。优先 GetPositionInfo 的 TrackDuration（跟随当前媒体），
    /// 不给时退回 GetMediaInfo 的 MediaDuration。
    /// expectedUri 非空时校验设备报的 URI：刚切媒体后设备仍可能报上一条的 URI/时长
    /// （实测踩过：投 2 分钟的片子读回上一部 2 小时片的 7341s、或 119s），对不上返回 null 由调用方重试。
    /// 读到的时长还必须大于本次起点 minSeconds，否则同样视为上一部片子的残留。
    /// </summary>
    Task<long?> GetMediaDurationSecondsAsync(
        DlanDevice device, string? expectedUri = null, long minSeconds = 0,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 读取渲染端传输状态（GetTransportInfo / CurrentTransportState，如 PLAYING/STOPPED/PAUSED）。
    /// 用于停止投屏后读回验证，设备不支持或解析失败时返回 null。
    /// </summary>
    Task<string?> GetTransportStateAsync(DlanDevice device, CancellationToken cancellationToken = default);
}
