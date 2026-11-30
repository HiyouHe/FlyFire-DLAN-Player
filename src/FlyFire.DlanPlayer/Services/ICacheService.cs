namespace FlyFire.DlanPlayer.Services;

/// <summary>播放缓存与临时文件管理。</summary>
public interface ICacheService
{
    /// <summary>缓存根目录（位于本地应用数据下）。</summary>
    string CacheDirectory { get; }

    /// <summary>当前缓存占用字节数。</summary>
    long GetCacheSizeBytes();

    /// <summary>清理全部缓存与临时文件，返回释放的字节数。</summary>
    long ClearCache();
}
