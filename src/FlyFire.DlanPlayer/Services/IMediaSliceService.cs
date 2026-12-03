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
    /// <param name="windowSeconds">
    /// 本段长度上限。整片复制会为 4K 影片写出数 GB 临时文件、并且要等好几分钟，
    /// 因此只切一段（默认 10 分钟），播完再切下一段。
    /// </param>
    /// <param name="progress">已写字节数回调，用于把进度回报到状态栏。</param>
    Task<string?> SliceAsync(
        string sourcePath,
        long startSeconds,
        int windowSeconds,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default);

    /// <summary>释放由本服务生成的临时文件。</summary>
    void Release(string? slicePath);

    /// <summary>清理上次运行遗留的切片文件（启动时调用，删不掉的留给下次）。</summary>
    void CleanupStaleSlices();
}
