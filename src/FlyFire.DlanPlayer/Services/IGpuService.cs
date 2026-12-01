using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>枚举本机显卡适配器（DXGI 顺序，与 libVLC --direct3d11-adapter 的索引一致）。</summary>
public interface IGpuService
{
    IReadOnlyList<GpuOption> GetAdapters();
}
