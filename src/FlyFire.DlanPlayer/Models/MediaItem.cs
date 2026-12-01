using CommunityToolkit.Mvvm.ComponentModel;

namespace FlyFire.DlanPlayer.Models;

public partial class MediaItem : ObservableObject
{
    [ObservableProperty] private string name = string.Empty;
    [ObservableProperty] private string meta = string.Empty;
    [ObservableProperty] private string source = string.Empty;
    [ObservableProperty] private string uri = string.Empty;
    // 分离音轨：DASH 站点（如 B站）视频流与音频流分开，libVLC 通过 :input-slave 加载音频。
    [ObservableProperty] private string slaveUri = string.Empty;
    [ObservableProperty] private string objectId = string.Empty;
    [ObservableProperty] private string parentId = string.Empty;
    [ObservableProperty] private string deviceUsn = string.Empty;
    [ObservableProperty] private bool isContainer;
    [ObservableProperty] private bool isPlaying;
    // 投屏元数据：DLNA res 属性 / 本地探测结果，用于生成正确的 DIDL，避免渲染器猜错宽高或格式
    [ObservableProperty] private string protocolInfo = string.Empty;
    [ObservableProperty] private string mimeType = string.Empty;
    [ObservableProperty] private long sizeBytes;
    [ObservableProperty] private long durationSeconds;
    [ObservableProperty] private int width;
    [ObservableProperty] private int height;

    public bool IsPlayable => !IsContainer && !string.IsNullOrWhiteSpace(Uri);
}
