namespace FlyFire.DlanPlayer.Services;

/// <summary>整片投屏的素材形态。</summary>
public enum CastPrepKind
{
    /// <summary>原文件本身就能被电视直读（MP4 且 moov 在前、或本来就是 TS）。</summary>
    Direct,

    /// <summary>容器/封装电视吃不下，已整片重封装成 TS（码流复制，不转码）。</summary>
    Repacked
}

/// <summary>准备结果：要共享出去的文件 + 它是原文件还是重封装产物。</summary>
public sealed record CastPreparedMedia(string Path, CastPrepKind Kind)
{
    /// <summary>重封装产物是缓存文件，停投时不能删（下次还要复用），由过期清理负责。</summary>
    public bool IsGenerated => Kind == CastPrepKind.Repacked;
}

/// <summary>
/// 投屏前的整片准备：决定「原文件直投」还是「整片重封装一次」。
/// 分段切片（每段 10 分钟）已降级为兜底路径，不再是主路径。
/// </summary>
public interface IMediaPrepService
{
    /// <summary>
    /// 准备整片素材；返回 null 表示无法整片投（调用方回退分段模式）。
    /// progress 回报 0~1 的重封装进度。
    /// </summary>
    Task<CastPreparedMedia?> PrepareWholeAsync(
        string sourcePath, IProgress<double>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>清理过期的重封装缓存与上次中断留下的半成品。</summary>
    void CleanupStale();
}
