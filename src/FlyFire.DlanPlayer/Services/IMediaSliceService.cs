namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 本地媒体预切片：把文件从指定起点转封装成临时文件，供 DLNA 渲染器从头播放，
/// 绕开部分设备对 HTTP 流 Seek 返回假 OK 的问题。
/// </summary>
public interface IMediaSliceService
{
    /// <summary>
    /// 从 sourcePath 的 startSeconds 处转封装出临时文件，返回临时文件路径；
    /// 失败返回 null（调用方回退到原文件分享 + Seek）。
    /// </summary>
    Task<string?> SliceAsync(string sourcePath, long startSeconds, CancellationToken cancellationToken = default);

    /// <summary>释放由本服务生成的临时文件。</summary>
    void Release(string? slicePath);
}
