using CommunityToolkit.Mvvm.ComponentModel;

namespace FlyFire.DlanPlayer.Models;

public partial class DlanDevice : ObservableObject
{
    [ObservableProperty] private string name = "未命名设备";
    [ObservableProperty] private string ipAddress = string.Empty;
    [ObservableProperty] private string location = string.Empty;
    [ObservableProperty] private string usn = string.Empty;
    [ObservableProperty] private string modelName = string.Empty;
    [ObservableProperty] private string contentDirectoryControlUrl = string.Empty;
    [ObservableProperty] private string contentDirectoryServiceType = string.Empty;
    [ObservableProperty] private string avTransportControlUrl = string.Empty;
    [ObservableProperty] private string avTransportServiceType = string.Empty;
    [ObservableProperty] private bool isOnline = true;
    [ObservableProperty] private int shareCount;
    [ObservableProperty] private bool isSelected;

    /// <summary>是否提供 ContentDirectory 共享服务（设备列表只选择这类设备）。</summary>
    public bool CanBrowseShares => !string.IsNullOrWhiteSpace(ContentDirectoryControlUrl);
    public bool CanCast => !string.IsNullOrWhiteSpace(AvTransportControlUrl);

    /// <summary>设备列表中的可选择状态：只有能提供共享服务的设备才能选中并浏览内容。</summary>
    public bool IsSelectable => CanBrowseShares;

    /// <summary>设备能力提示：置灰设备仍可投屏时给出说明，便于用户通过投屏菜单使用。</summary>
    public string ServiceHint => CanBrowseShares
        ? "可浏览共享"
        : CanCast
            ? "投屏接收端 · 无共享服务"
            : "未发现可用服务";

    public override string ToString() => Name;
}
