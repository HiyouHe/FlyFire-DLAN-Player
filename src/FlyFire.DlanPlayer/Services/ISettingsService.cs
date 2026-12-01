namespace FlyFire.DlanPlayer.Services;

/// <summary>解码相关设置的持久化。</summary>
public interface ISettingsService
{
    /// <summary>解码模式：auto / d3d11va / dxva2 / none(软解)</summary>
    string DecodeMode { get; set; }

    /// <summary>选中的显卡适配器索引（-1 表示自动/不指定）。</summary>
    int GpuAdapterIndex { get; set; }

    void Save();
}
