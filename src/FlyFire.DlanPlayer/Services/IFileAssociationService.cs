namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 把本播放器登记到 Windows 的「打开方式」里，并支持接管双击默认程序。
/// 只写当前用户 HKCU\Software\Classes，不需要管理员权限，也不改其他用户配置。
/// </summary>
public interface IFileAssociationService
{
    /// <summary>本播放器声明支持的媒体扩展名（与「打开本地文件」对话框过滤器一致）。</summary>
    IReadOnlyList<string> Extensions { get; }

    /// <summary>ProgId 的 open 命令是否已经指向当前 exe（换目录后会自动更新）。</summary>
    bool IsRegistered { get; }

    /// <summary>是否已把这些扩展名的默认程序都指向本播放器。</summary>
    bool IsDefault { get; }

    /// <summary>登记 ProgId + 每个扩展名的 OpenWithProgids，让本播放器出现在「打开方式」里；不动用户现有默认程序。</summary>
    void Register();

    /// <summary>把这些扩展名的默认程序指向本播放器（takeOver=true），或撤销自己设过的默认项。</summary>
    void SetDefault(bool takeOver);
}
