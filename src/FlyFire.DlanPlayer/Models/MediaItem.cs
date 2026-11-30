using CommunityToolkit.Mvvm.ComponentModel;

namespace FlyFire.DlanPlayer.Models;

public partial class MediaItem : ObservableObject
{
    [ObservableProperty] private string name = string.Empty;
    [ObservableProperty] private string meta = string.Empty;
    [ObservableProperty] private string source = string.Empty;
    [ObservableProperty] private string uri = string.Empty;
    [ObservableProperty] private string objectId = string.Empty;
    [ObservableProperty] private string parentId = string.Empty;
    [ObservableProperty] private string deviceUsn = string.Empty;
    [ObservableProperty] private bool isContainer;
    [ObservableProperty] private bool isPlaying;

    public bool IsPlayable => !IsContainer && !string.IsNullOrWhiteSpace(Uri);
}
