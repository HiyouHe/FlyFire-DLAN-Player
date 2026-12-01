using System.IO;
using System.Text.Json;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 把设置以 JSON 存到 %LOCALAPPDATA%\FlyFire DLAN Player\settings.json。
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

    public void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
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
                    return loaded;
            }
        }
        catch
        {
            // 配置文件损坏时回退默认值
        }
        return new SettingsData();
    }

    private sealed class SettingsData
    {
        public string DecodeMode { get; set; } = "auto";
        public int GpuAdapterIndex { get; set; } = -1;
    }
}
