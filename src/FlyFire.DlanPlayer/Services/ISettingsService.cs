namespace FlyFire.DlanPlayer.Services;

/// <summary>应用设置的持久化接口（解码 / 网络 / AI 字幕）。</summary>
public interface ISettingsService
{
    /// <summary>解码模式：auto / d3d11va / dxva2 / none(软解)</summary>
    string DecodeMode { get; set; }

    /// <summary>选中的显卡适配器索引（-1 表示自动/不指定）。</summary>
    int GpuAdapterIndex { get; set; }

    /// <summary>局域网设备发现窗口时长（秒）。</summary>
    int DiscoveryWindowSeconds { get; set; }

    /// <summary>投屏按钮快速发现设备时长（秒）。</summary>
    int CastDiscoverySeconds { get; set; }

    /// <summary>DLNA SOAP 请求超时（秒），作用于共享浏览与投屏控制。</summary>
    int SoapTimeoutSeconds { get; set; }

    /// <summary>单次共享浏览请求条数。</summary>
    int BrowsePageSize { get; set; }

    /// <summary>AI 字幕字号（像素）。</summary>
    int SubtitleFontSize { get; set; }

    /// <summary>字幕显示在画面顶部（false=底部）。</summary>
    bool SubtitlePositionTop { get; set; }

    /// <summary>是否显示 Vosk 的临时识别结果（partial）。</summary>
    bool SubtitleShowPartial { get; set; }

    /// <summary>播放模式枚举值：0=列表循环 1=顺序 2=单曲循环 3=随机。</summary>
    int PlayMode { get; set; }

    /// <summary>主题色索引（0-14）。</summary>
    int ThemeColor { get; set; }

    /// <summary>界面语言代码；auto=跟随系统。</summary>
    string Language { get; set; }

    /// <summary>是否从上次停下的位置续播（默认开启）。</summary>
    bool ResumePlayback { get; set; }

    /// <summary>是否启用均衡器。</summary>
    bool EqEnabled { get; set; }

    /// <summary>均衡器预设索引（0=平坦 1=流行 2=摇滚 3=古典 4=人声 5=低音）。</summary>
    int EqPreset { get; set; }

    /// <summary>是否启用音量标准化（压制片源间的音量差）。</summary>
    bool VolumeNormalize { get; set; }

    /// <summary>选定的音频输出设备 ID；null/空表示跟随系统默认。重启后沿用。</summary>
    string? AudioDeviceId { get; set; }

    /// <summary>左栏（局域网设备）宽度，像素；用户拖动分隔条后记住。</summary>
    int LeftPanelWidth { get; set; }

    /// <summary>右栏（播放列表/继续观看）宽度，像素；用户拖动分隔条后记住。</summary>
    int RightPanelWidth { get; set; }

    /// <summary>是否已经尝试过把图标固定到任务栏（只试一次，避免每次启动都试）。</summary>
    bool TaskbarPinAttempted { get; set; }

    void Save();
}
