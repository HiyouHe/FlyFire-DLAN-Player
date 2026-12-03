using System.IO;
using Microsoft.Win32;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 文件关联的注册表实现。
/// 层次结构全部挂在 HKCU\Software\Classes：
///   FlyFireDLANPlayer.Media\shell\open\command  → "exe" "%1"
///   .mp4\OpenWithProgids\FlyFireDLANPlayer.Media → 让本播放器出现在「打开方式」
///   .mp4\(默认) → 仅当用户主动点了「设为默认播放器」才写
/// 撤销默认时只会删掉值等于本 ProgId 的项，不会碰用户原本指向别的播放器的默认值。
/// </summary>
public sealed class FileAssociationService : IFileAssociationService
{
    /// <summary>本播放器在注册表里的程序标识。</summary>
    public const string ProgId = "FlyFireDLANPlayer.Media";

    private const string ProgIdKey = @"Software\Classes\" + ProgId;

    /// <summary>
    /// 视频扩展名（覆盖 libVLC 3.0.21 常见解复用器 + 国内常见的 rmvb/divx/mxf 等）。
    /// 安装器与卸载脚本里的清单必须与这里一致。
    /// </summary>
    public static readonly string[] VideoExtensions =
    [
        ".mp4", ".m4v", ".mkv", ".avi", ".mov", ".qt", ".flv", ".f4v", ".ts", ".m2ts", ".mts",
        ".webm", ".wmv", ".asf", ".mpg", ".mpeg", ".mpe", ".m1v", ".m2v", ".mp2v", ".vob",
        ".rmvb", ".rm", ".3gp", ".3g2", ".ogv", ".divx", ".mxf", ".wtv", ".dvr-ms", ".amv"
    ];

    /// <summary>音频扩展名。</summary>
    public static readonly string[] AudioExtensions =
    [
        ".mp3", ".flac", ".aac", ".wav", ".m4a", ".opus", ".ogg", ".wma", ".ape", ".m3u", ".m3u8"
    ];

    /// <summary>本播放器声明支持的全部扩展名（视频在前，音频在后）。</summary>
    private static readonly string[] MediaExtensions = [.. VideoExtensions, .. AudioExtensions];

    public IReadOnlyList<string> Extensions => MediaExtensions;

    private static string ExecutablePath =>
        Environment.ProcessPath
        ?? Path.Combine(AppContext.BaseDirectory, "FlyFireDLANPlayer.exe");

    private static string OpenCommand => $"\"{ExecutablePath}\" \"%1\"";

    public bool IsRegistered
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(ProgIdKey + @"\shell\open\command");
                return string.Equals(key?.GetValue(null) as string, OpenCommand, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                AppLog.Write($"读取文件关联状态失败：{ex.Message}");
                return false;
            }
        }
    }

    /// <summary>
    /// 统计真正生效的默认程序里有多少个指向本播放器。
    /// 只读 UserChoice 会得到一个恒为 0 的结果（系统不让程序写），
    /// 所以 31 个格式全中只作为"全部接管"的加分描述，界面按 x/31 回显。
    /// 注意：这里只提供计数，不要再额外暴露 bool 形式的"是否默认"，
    /// Win10/11 上它必然是"部分生效"，会误导调用方。
    /// </summary>
    public (int Matched, int Total) DefaultCoverage
    {
        get
        {
            try
            {
                var matched = MediaExtensions.Count(ext =>
                    string.Equals(ReadEffectiveDefault(ext), ProgId, StringComparison.OrdinalIgnoreCase));
                return (matched, MediaExtensions.Length);
            }
            catch (Exception ex)
            {
                AppLog.Write($"读取默认播放器状态失败：{ex.Message}");
                return (0, MediaExtensions.Length);
            }
        }
    }

    /// <summary>
    /// 读取某个扩展名「真正生效」的默认程序。
    /// Win10 起实际由 Explorer\FileExts\.ext\UserChoice 决定（带哈希校验，程序无法伪造），
    /// HKCU\Software\Classes\.ext 的默认值只是兜底。以前只读后者，导致
    /// 明明没生效却显示"已设为默认"、设置也不起作用。
    /// </summary>
    private static string? ReadEffectiveDefault(string ext)
    {
        using (var userChoice = Registry.CurrentUser.OpenSubKey(
                   @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + ext + @"\UserChoice"))
        {
            var progId = userChoice?.GetValue("ProgId") as string;
            if (!string.IsNullOrEmpty(progId))
                return progId;
        }

        using var classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ext);
        return classes?.GetValue(null) as string;
    }

    /// <summary>本次 SetDefault 是否因为系统限制而改为打开系统「默认应用」页。</summary>
    public bool OpenedSystemSettings { get; private set; }

    public void Register()
    {
        try
        {
            // 命令没变就不重写 ProgId，只补可能新加的扩展名（升级后新增格式也能立刻生效）
            if (!IsRegistered)
            {
                using var prog = Registry.CurrentUser.CreateSubKey(ProgIdKey);
                prog.SetValue(null, "FlyFire DLAN 媒体文件");
                using (var icon = prog.CreateSubKey("DefaultIcon"))
                    icon.SetValue(null, $"\"{ExecutablePath}\",0");
                using (var command = prog.CreateSubKey(@"shell\open\command"))
                    command.SetValue(null, OpenCommand);
            }

            foreach (var ext in MediaExtensions)
            {
                using var key = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ext}\OpenWithProgids");
                // OpenWithProgids 只认值名，值本身留空即可；这里用 REG_SZ 而不是 REG_NONE，
                // .NET 的 RegistryValueKind.None 只接受 byte[]，传字符串会抛类型不匹配。
                key.SetValue(ProgId, string.Empty);
            }
        }
        catch (Exception ex)
        {
            AppLog.Write($"注册文件关联失败：{ex.Message}");
        }
    }

    public void SetDefault(bool takeOver)
    {
        OpenedSystemSettings = false;
        Register();

        if (!takeOver)
        {
            Restore();
            return;
        }

        TakeOverAll();
    }

    /// <summary>
    /// 把全部媒体扩展名的默认程序接管到本播放器，并在系统中登记「默认应用」条目。
    /// Win10/11 真正生效的是 HKCU\...\FileExts\.ext\UserChoice（带哈希，程序无法伪造），
    /// 但它可以被删除——删掉后系统回落到 HKCU\Software\Classes\.ext 的默认值（我们写的 ProgId）。
    /// 所以这里做三件事：写类默认值 → 清掉指向别的程序的 UserChoice → 登记 Capabilities
    /// （让本程序出现在「默认应用 → 按应用设置默认值」里，用户可以一键全部改回）。
    /// 返回成功接管的扩展名数量。
    /// </summary>
    public int TakeOverAll()
    {
        Register();
        RegisterCapabilities();

        var taken = 0;
        foreach (var ext in MediaExtensions)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext))
                {
                    var current = key.GetValue(null) as string;
                    if (!string.Equals(current, ProgId, StringComparison.OrdinalIgnoreCase))
                    {
                        // 记下原默认程序，撤销默认时原样还回去
                        Backup(ext, current);
                        key.SetValue(null, ProgId);
                    }
                }

                if (ClearForeignUserChoice(ext))
                    taken++;
                else if (string.Equals(ReadEffectiveDefault(ext), ProgId, StringComparison.OrdinalIgnoreCase))
                    taken++;
            }
            catch (Exception ex)
            {
                AppLog.Write($"接管 .{ext.TrimStart('.')} 关联失败：{ex.Message}");
            }
        }

        AppLog.Write($"默认关联接管完成：{taken}/{MediaExtensions.Length}");
        return taken;
    }

    /// <summary>
    /// 删除阻挠类默认值生效的 UserChoice。
    /// 已经指向本程序时保留（没必要动），指向别的程序时删除——这是让类默认值生效的唯一途径。
    /// </summary>
    private static bool ClearForeignUserChoice(string ext)
    {
        var path = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + ext + @"\UserChoice";
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(path))
            {
                if (key is null)
                    return false;
                if (string.Equals(key.GetValue("ProgId") as string, ProgId, StringComparison.OrdinalIgnoreCase))
                    return false;
            }

            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Write($"清理 .{ext.TrimStart('.')} 的 UserChoice 失败（系统可能仍按旧默认程序打开）：{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 登记 RegisteredApplications / Capabilities：这样「默认应用」设置页里能按应用一次性
    /// 把本播放器设为所有格式的默认程序，用户点一次即可覆盖系统残留。
    /// </summary>
    private static void RegisterCapabilities()
    {
        try
        {
            using var capabilities = Registry.CurrentUser.CreateSubKey(@"Software\FlyFireDLANPlayer\Capabilities");
            capabilities.SetValue("ApplicationName", "FlyFire DLAN Player");
            capabilities.SetValue("ApplicationDescription", "飞火 DLAN 播放器：本地/局域网媒体播放与投屏");
            capabilities.SetValue("ApplicationIcon", $"\"{ExecutablePath}\",0");

            using (var fa = capabilities.CreateSubKey("FileAssociations"))
            {
                foreach (var ext in MediaExtensions)
                    fa.SetValue(ext, ProgId);
            }

            using var registered = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications");
            registered.SetValue("FlyFire DLAN Player", @"Software\FlyFireDLANPlayer\Capabilities");
        }
        catch (Exception ex)
        {
            AppLog.Write($"登记默认应用条目失败：{ex.Message}");
        }
    }

    /// <summary>把被接管的扩展名默认程序还回接管前的状态。</summary>
    private static void Restore()
    {
        try
        {
            foreach (var ext in MediaExtensions)
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ext, writable: true);
                if (key is null || !string.Equals(key.GetValue(null) as string, ProgId, StringComparison.OrdinalIgnoreCase))
                    continue; // 不是我们占的，不动

                var original = ReadBackup(ext);
                if (string.IsNullOrEmpty(original))
                    key.DeleteValue(string.Empty, throwOnMissingValue: false);
                else
                    key.SetValue(null, original);
            }
        }
        catch (Exception ex)
        {
            AppLog.Write($"还原默认播放器失败：{ex.Message}");
        }

        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(ProgIdKey + @"\Backup", throwOnMissingSubKey: false);
        }
        catch
        {
            // 备份清理失败不影响还原结果
        }
    }

    private static void Backup(string ext, string? original)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(ProgIdKey + @"\Backup");
            // 已有备份就不覆盖：保留「最初接管前」的程序，而不是上一次接管时的中间状态
            if (key.GetValue(ext) is not null)
                return;
            key.SetValue(ext, original ?? string.Empty);
        }
        catch (Exception ex)
        {
            AppLog.Write($"备份默认程序失败：{ex.Message}");
        }
    }

    private static string? ReadBackup(string ext)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(ProgIdKey + @"\Backup");
            return key?.GetValue(ext) as string;
        }
        catch
        {
            return null;
        }
    }
}
