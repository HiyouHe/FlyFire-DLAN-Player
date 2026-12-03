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
    /// Win10 起实际生效值由 Explorer\FileExts\.ext\UserChoice（+ Win11 24H2 的 UserChoiceLatest）
    /// 决定，程序写不了也伪造不了，所以这里按"真实生效数/总数"回显，不做"全部接管"的假象。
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
    /// Win10 起实际由 Explorer\FileExts\.ext\UserChoice 决定（带哈希校验，程序无法伪造）；
    /// Win11 24H2 又多了一份 UserChoiceLatest（ProgId 放在同名子键的默认值里）——
    /// 只读 UserChoice 会漏掉这类机器，导致明明还指着别的播放器却显示"已设为默认"。
    /// </summary>
    private static string? ReadEffectiveDefault(string ext)
    {
        var basePath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + ext + @"\";

        using (var userChoice = Registry.CurrentUser.OpenSubKey(basePath + "UserChoice"))
        {
            if (userChoice?.GetValue("ProgId") is string progId && !string.IsNullOrEmpty(progId))
                return progId;
        }

        using (var latest = Registry.CurrentUser.OpenSubKey(basePath + @"UserChoiceLatest"))
        using (var latestProg = latest?.OpenSubKey("ProgId"))
        {
            if (latestProg?.GetValue(null) is string progId && !string.IsNullOrEmpty(progId))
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
    /// 把全部媒体扩展名的类默认值写成本播放器，并登记 Capabilities，最后打开系统的
    /// 「默认应用 → FlyFire DLAN Player」页面让用户确认，返回当前真正生效的扩展名数量。
    ///
    /// 为什么不能直接改默认：Win10/11 生效的是 FileExts\.ext\UserChoice 与 UserChoiceLatest，
    /// 两者都带系统校验的 Hash（掺了不可知的盐），第三方程序既写不了也伪造不出来；
    /// 删掉它们也不解决——系统会按内置的应用记录重新生成，甚至把扩展名锁死在「媒体播放器」上
    /// （本机实测：删掉 .mkv 的 UserChoice/UserChoiceLatest 后，双击仍由 Microsoft.Media.Player 打开，
    /// 图标也是它的）。所以唯一可靠、且被微软支持的通路是：登记好 Capabilities，
    /// 打开设置页由用户在该列表里逐条把格式选成本播放器（可用「全选默认」的页面只在部分版本提供），
    /// 之后双击与图标都会跟着切过来。
    /// </summary>
    public int TakeOverAll(bool openSettingsPage = true)
    {
        Register();
        RegisterCapabilities();

        foreach (var ext in MediaExtensions)
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext);
                var current = key.GetValue(null) as string;
                if (string.Equals(current, ProgId, StringComparison.OrdinalIgnoreCase))
                    continue;

                // 记下原默认程序，撤销默认时原样还回去
                Backup(ext, current);
                key.SetValue(null, ProgId);
            }
            catch (Exception ex)
            {
                AppLog.Write($"写入 .{ext.TrimStart('.')} 的类默认值失败：{ex.Message}");
            }
        }

        // 不通知一下 Explorer，图标/类型名会一直用旧缓存，看起来像"没生效"
        NotifyShellAssociationChanged();

        var taken = DefaultCoverage.Matched;
        AppLog.Write($"默认关联候选写入完成，当前实际生效 {taken}/{MediaExtensions.Length}");

        OpenedSystemSettings = openSettingsPage && OpenDefaultAppsPage();
        return taken;
    }

    /// <summary>打开本程序在「默认应用」里的专属页面（Windows 11 支持按 registeredAppUser 直达）。</summary>
    private static bool OpenDefaultAppsPage()
    {
        const string appName = "FlyFire DLAN Player";
        string[] targets =
        [
            $"ms-settings:defaultapps?registeredAppUser={Uri.EscapeDataString(appName)}",
            "ms-settings:defaultapps"
        ];

        foreach (var target in targets)
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Write($"打开默认应用设置页失败（{target}）：{ex.Message}");
            }
        }

        return false;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    /// <summary>通知 Shell「关联变了」，让图标与类型名立刻刷新，不用等重启资源管理器。</summary>
    private static void NotifyShellAssociationChanged()
    {
        try
        {
            const int SHCNE_ASSOCCHANGED = 0x08000000;
            const uint SHCNF_IDLIST = 0x0000;
            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            AppLog.Write($"通知 Shell 关联变更失败：{ex.Message}");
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
