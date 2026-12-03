using System.IO;
using System.Text.Json;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 把设置以 JSON 存到 %LOCALAPPDATA%\FlyFire DLAN Player\settings.json。
/// 新增字段带默认值，旧配置文件缺失字段时自动回退，不影响升级。
/// </summary>
public sealed class SettingsService : ISettingsService
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FlyFire DLAN Player", "settings.json");

    private readonly SettingsData data;

    public SettingsService()
    {
        data = Load();
    }

    public string DecodeMode
    {
        get => data.DecodeMode;
        set => data.DecodeMode = value;
    }

    public int GpuAdapterIndex
    {
        get => data.GpuAdapterIndex;
        set => data.GpuAdapterIndex = value;
    }

    public int DiscoveryWindowSeconds
    {
        get => data.DiscoveryWindowSeconds;
        set => data.DiscoveryWindowSeconds = value;
    }

    public int CastDiscoverySeconds
    {
        get => data.CastDiscoverySeconds;
        set => data.CastDiscoverySeconds = value;
    }

    public int SoapTimeoutSeconds
    {
        get => data.SoapTimeoutSeconds;
        set => data.SoapTimeoutSeconds = value;
    }

    public int BrowsePageSize
    {
        get => data.BrowsePageSize;
        set => data.BrowsePageSize = value;
    }

    public int SubtitleFontSize
    {
        get => data.SubtitleFontSize;
        set => data.SubtitleFontSize = value;
    }

    public bool SubtitlePositionTop
    {
        get => data.SubtitlePositionTop;
        set => data.SubtitlePositionTop = value;
    }

    public bool SubtitleShowPartial
    {
        get => data.SubtitleShowPartial;
        set => data.SubtitleShowPartial = value;
    }

    public int PlayMode
    {
        get => data.PlayMode;
        set => data.PlayMode = value;
    }

    public int ThemeColor
    {
        get => data.ThemeColor;
        set => data.ThemeColor = value;
    }

    public string Language
    {
        get => data.Language;
        set => data.Language = value;
    }

    public bool ResumePlayback
    {
        get => data.ResumePlayback;
        set => data.ResumePlayback = value;
    }

    public bool EqEnabled
    {
        get => data.EqEnabled;
        set => data.EqEnabled = value;
    }

    public int EqPreset
    {
        get => data.EqPreset;
        set => data.EqPreset = value;
    }

    public bool VolumeNormalize
    {
        get => data.VolumeNormalize;
        set => data.VolumeNormalize = value;
    }

    public string? AudioDeviceId
    {
        get => data.AudioDeviceId;
        set => data.AudioDeviceId = string.IsNullOrWhiteSpace(value) ? null : value;
    }

    public int LeftPanelWidth
    {
        get => data.LeftPanelWidth;
        set => data.LeftPanelWidth = value;
    }

    public int RightPanelWidth
    {
        get => data.RightPanelWidth;
        set => data.RightPanelWidth = value;
    }

    public bool TaskbarPinAttempted
    {
        get => data.TaskbarPinAttempted;
        set => data.TaskbarPinAttempted = value;
    }

    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            // 原子写：直接覆盖时如果断电/崩溃写到一半，settings.json 就成半截 JSON，
            // 下次启动解析失败会静默回落默认值，用户所有偏好全丢。
            JsonFileStore.WriteAtomic(SettingsPath, json);
        }
        catch
        {
            // 设置无法写盘时保持内存态，不影响本次运行
        }
    }

    private static SettingsData Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = JsonSerializer.Deserialize<SettingsData>(File.ReadAllText(SettingsPath));
                if (loaded is not null)
                {
                    // 对数值型做边界归一，避免旧文件或手工编辑写入非法值
                    loaded.DiscoveryWindowSeconds = Clamp(loaded.DiscoveryWindowSeconds, 2, 30, 8);
                    loaded.CastDiscoverySeconds = Clamp(loaded.CastDiscoverySeconds, 1, 15, 3);
                    loaded.SoapTimeoutSeconds = Clamp(loaded.SoapTimeoutSeconds, 3, 60, 15);
                    loaded.BrowsePageSize = Clamp(loaded.BrowsePageSize, 100, 5000, 1000);
                    loaded.SubtitleFontSize = Clamp(loaded.SubtitleFontSize, 12, 48, 20);
                    loaded.PlayMode = Math.Clamp(loaded.PlayMode, 0, 3);
                    loaded.EqPreset = Math.Clamp(loaded.EqPreset, 0, 5);
                    loaded.LeftPanelWidth = Clamp(loaded.LeftPanelWidth, 160, 640, 240);
                    loaded.RightPanelWidth = Clamp(loaded.RightPanelWidth, 160, 640, 240);
                    return loaded;
                }
            }
        }
        catch
        {
            // 配置文件损坏时回退默认值
        }
        return new SettingsData();
    }

    private static int Clamp(int value, int min, int max, int fallback) =>
        value <= 0 ? fallback : Math.Clamp(value, min, max);

    private sealed class SettingsData
    {
        public string DecodeMode { get; set; } = "auto";
        public int GpuAdapterIndex { get; set; } = -1;
        public int DiscoveryWindowSeconds { get; set; } = 8;
        public int CastDiscoverySeconds { get; set; } = 3;
        public int SoapTimeoutSeconds { get; set; } = 15;
        public int BrowsePageSize { get; set; } = 1000;
        public int SubtitleFontSize { get; set; } = 20;
        public bool SubtitlePositionTop { get; set; } = false;
        public bool SubtitleShowPartial { get; set; } = true;
        public int PlayMode { get; set; } = 0;
        public int ThemeColor { get; set; } = 0;
        public string Language { get; set; } = "auto";
        public bool ResumePlayback { get; set; } = true;
        public bool EqEnabled { get; set; } = false;
        public int EqPreset { get; set; } = 0;
        public bool VolumeNormalize { get; set; } = false;
        public string? AudioDeviceId { get; set; } = null;
        public int LeftPanelWidth { get; set; } = 240;
        public int RightPanelWidth { get; set; } = 240;
        public bool TaskbarPinAttempted { get; set; } = false;
    }
}
