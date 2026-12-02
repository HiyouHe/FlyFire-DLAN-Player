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
            using var key = Registry.CurrentUser.OpenSubKey(ProgIdKey + @"\shell\open\command");
            return string.Equals(key?.GetValue(null) as string, OpenCommand, StringComparison.OrdinalIgnoreCase);
        }
    }

    public bool IsDefault
    {
        get
        {
            foreach (var ext in MediaExtensions)
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ext);
                if (!string.Equals(key?.GetValue(null) as string, ProgId, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }
    }

    public void Register()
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

    public void SetDefault(bool takeOver)
    {
        Register();

        if (!takeOver)
        {
            Restore();
            return;
        }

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

    /// <summary>把被接管的扩展名默认程序还回接管前的状态。</summary>
    private static void Restore()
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
        using var key = Registry.CurrentUser.CreateSubKey(ProgIdKey + @"\Backup");
        key.SetValue(ext, original ?? string.Empty);
    }

    private static string? ReadBackup(string ext)
    {
        using var key = Registry.CurrentUser.OpenSubKey(ProgIdKey + @"\Backup");
        return key?.GetValue(ext) as string;
    }
}
