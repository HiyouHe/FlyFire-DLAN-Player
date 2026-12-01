namespace FlyFire.DlanPlayer.Models;

/// <summary>显卡适配器选项，Index 对应 libVLC 的 --direct3d11-adapter 索引。</summary>
public sealed class GpuOption
{
    public int Index { get; init; }
    public string Name { get; init; } = string.Empty;
    public override string ToString() => Name;
}
