using System.Diagnostics;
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
    /// 声明支持的扩展名。范围对齐 libVLC 3.0.21 的解复用器覆盖面，
    /// 并与「打开本地文件」对话框的过滤器保持同一份清单，避免两处各说一套。
    /// </summary>
    private static readonly string[] MediaExtensions =
    [
        ".mp4", ".mkv", ".avi", ".mov", ".flv", ".f4v", ".ts", ".m2ts", ".mts", ".webm",
        ".wmv", ".asf", ".mpg", ".mpeg", ".vob", ".rmvb", ".rm", ".3gp", ".ogv", ".divx",
        ".mp3", ".flac", ".aac", ".wav", ".m4a", ".opus", ".ogg", ".wma", ".ape", ".m3u", ".m3u8"
    ];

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

    /// <summary>是否有至少一个扩展名已经真正用本播放器打开（Win10/11 上不可能全中）。</summary>
    public bool IsDefault => DefaultCoverage.Matched > 0;

    /// <summary>
    /// 统计真正生效的默认程序里有多少个指向本播放器。
    /// 只读 UserChoice 会得到一个恒为 0 的结果（系统不让程序写），
    /// 所以 31 个格式全中只作为"全部接管"的加分描述，界面按 x/31 回显。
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

        try
        {
            foreach (var ext in MediaExtensions)
            {
                using var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext);
                var current = key.GetValue(null) as string;
                if (string.Equals(current, ProgId, StringComparison.OrdinalIgnoreCase))
                    continue;

                // 记下原默认程序，取消默认时原样还回去（用户不必再去系统设置里重选）
                Backup(ext, current);
                key.SetValue(null, ProgId);
            }
        }
        catch (Exception ex)
        {
            AppLog.Write($"设为默认播放器失败：{ex.Message}");
        }

        // Win10/11 的 UserChoice 带哈希，第三方程序写不了，直接改类默认值不生效。
        // 与其让用户以为设置成功，不如老实把系统「默认应用」页打开，让他在系统界面里选。
        if (OperatingSystem.IsWindowsVersionAtLeast(10))
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
                OpenedSystemSettings = true;
            }
            catch (Exception ex)
            {
                AppLog.Write($"打开系统默认应用设置失败：{ex.Message}");
            }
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
