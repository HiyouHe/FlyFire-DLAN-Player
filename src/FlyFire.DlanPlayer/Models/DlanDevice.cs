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

    public bool CanBrowseShares => !string.IsNullOrWhiteSpace(ContentDirectoryControlUrl);
    public bool CanCast => !string.IsNullOrWhiteSpace(AvTransportControlUrl);

    public override string ToString() => Name;
}
