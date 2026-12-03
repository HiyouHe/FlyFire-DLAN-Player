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

    /// <summary>
    /// 真正生效的默认程序里，有多少个扩展名已经指向本播放器。
    /// Win10/11 的 UserChoice 只能用户在系统界面里逐个选择，31 个格式全中几乎不可能，
    /// 所以界面按「x/31」回显，而不是一个非黑即白的 bool。
    /// </summary>
    (int Matched, int Total) DefaultCoverage { get; }

    /// <summary>最近一次 SetDefault(true) 是否因为 Win10/11 限制而改为打开系统「默认应用」页。</summary>
    bool OpenedSystemSettings { get; }

    /// <summary>登记 ProgId + 每个扩展名的 OpenWithProgids，让本播放器出现在「打开方式」里；不动用户现有默认程序。</summary>
    void Register();

    /// <summary>把这些扩展名的默认程序指向本播放器（takeOver=true），或撤销自己设过的默认项。</summary>
    void SetDefault(bool takeOver);

    /// <summary>
    /// 接管全部媒体扩展名的默认程序并登记「默认应用」条目，返回接管的扩展名数量。
    /// 安装器安装完成后会用 --register-defaults 调用同一条路径。
    /// </summary>
    /// <param name="openSettingsPage">
    /// 是否顺带打开系统「默认应用」页让用户确认。安装程序传 false：装完直接结束，
    /// 不要替用户弹一个设置窗口出来。
    /// </param>
    int TakeOverAll(bool openSettingsPage = true);
}
