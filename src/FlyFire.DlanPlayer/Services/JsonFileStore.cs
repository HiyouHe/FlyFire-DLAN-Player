using System.IO;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// JSON 状态文件的统一下盘方式：写同目录临时文件 → 原子替换目标。
/// 直接 <see cref="File.WriteAllText(string, string)"/> 会先截断再写，进程被杀/断电/磁盘满发生在中途时
/// 文件只剩半截 JSON，而所有 Load 都是"解析失败就静默回退默认值"，用户只会看到历史/列表凭空消失。
/// </summary>
public static class JsonFileStore
{
    /// <summary>
    /// 原子写入。<paramref name="path"/> 所在目录不存在时自动创建。
    /// 替换失败（被占用/杀软锁定/跨卷）时退回整体覆盖，至少把内容写进去，不残留 .tmp。
    /// </summary>
    public static void WriteAtomic(string path, string json)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        var temp = path + ".tmp";
        File.WriteAllText(temp, json);

        try
        {
            if (File.Exists(path))
                File.Replace(temp, path, null);
            else
                File.Move(temp, path);
        }
        catch (Exception ex)
        {
            AppLog.Write($"原子写失败（{Path.GetFileName(path)}），改用直接覆盖：{ex.GetType().Name} {ex.Message}");
            try
            {
                File.Move(temp, path, overwrite: true);
            }
            catch
            {
                // 覆盖也失败（目标被独占锁定/只读）：清掉自己的 .tmp 再抛给调用方，
                // 绝不留半截文件和临时文件给下次启动
                try
                {
                    File.Delete(temp);
                }
                catch
                {
                    // 临时文件也删不掉时保持现状
                }
                throw;
            }
        }
    }
}
