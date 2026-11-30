using System.IO;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 管理本应用生成的缓存与临时文件：
/// - %LOCALAPPDATA%\FlyFire DLAN Player\cache（播放/字幕缓存）
/// - 系统临时目录中本应用遗留的 flyfire-* 文件（异常退出残留）
/// 只删除本应用自己创建的目录/文件，不触碰用户其他数据。
/// </summary>
public sealed class CacheService : ICacheService
{
    private const string AppFolder = "FlyFire DLAN Player";

    public string CacheDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        AppFolder, "cache");

    public long GetCacheSizeBytes()
    {
        var total = 0L;
        total += DirectorySize(CacheDirectory);
        total += OrphanedTempFiles().Sum(f => SafeFileSize(f));
        return total;
    }

    public long ClearCache()
    {
        var before = GetCacheSizeBytes();

        TryDeleteDirectory(CacheDirectory);
        try
        {
            Directory.CreateDirectory(CacheDirectory);
        }
        catch
        {
            // 目录创建失败不影响清理结果统计
        }

        foreach (var file in OrphanedTempFiles())
        {
            try
            {
                File.Delete(file);
            }
            catch
            {
                // 被占用的临时文件留待下次清理
            }
        }

        return Math.Max(0, before - GetCacheSizeBytes());
    }

    private static long DirectorySize(string path)
    {
        long total = 0;
        try
        {
            if (!Directory.Exists(path))
                return 0;

            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                total += SafeFileSize(file);
        }
        catch
        {
            // 忽略无法访问的文件
        }

        return total;
    }

    private static long SafeFileSize(string path)
    {
        try
        {
            return new FileInfo(path).Length;
        }
        catch
        {
            return 0;
        }
    }

    private static IEnumerable<string> OrphanedTempFiles()
    {
        try
        {
            return Directory.EnumerateFiles(Path.GetTempPath(), "flyfire-*", SearchOption.TopDirectoryOnly);
        }
        catch
        {
            return [];
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch
        {
            // 目录可能被占用，忽略
        }
    }
}
