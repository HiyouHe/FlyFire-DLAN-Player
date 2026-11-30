namespace FlyFire.DlanPlayer.Models;

/// <summary>libVLC 枚举出的音频输出设备选项。</summary>
public sealed record AudioDeviceOption(string DeviceIdentifier, string Description)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Description) ? DeviceIdentifier : Description;
}
