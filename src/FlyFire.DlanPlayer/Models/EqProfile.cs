namespace FlyFire.DlanPlayer.Models;

/// <summary>
/// 均衡器预设。libVLC 的 10 段带宽是固定的：
/// 60 / 170 / 310 / 600 / 1k / 3k / 6k / 12k / 14k / 16k Hz，增益单位 dB（-20 ~ +20）。
/// 预设值据此调好，直接按段号 SetAmp，不需要再做频率换算。
/// </summary>
public sealed record EqProfile(string Key, float Preamp, float[] Amps);

public static class EqProfiles
{
    /// <summary>libVLC 固定 10 段，段号即数组下标。</summary>
    public static readonly IReadOnlyList<EqProfile> All =
    [
        new("flat",      0f,    [0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f]),
        new("pop",      -1f,    [-1f, 2f, 4f, 4f, 1f, -1.5f, -1.5f, -1f, 0f, 0f]),
        new("rock",      0f,    [5f, 4f, 2f, -1f, -2f, 1f, 3f, 4f, 5f, 5f]),
        new("classical", 0f,    [4.5f, 3.5f, 2.5f, 1.5f, -0.5f, -1.5f, -2f, -2.5f, -3f, -3f]),
        new("vocal",     0f,    [-1f, -1.5f, 0f, 2f, 3.5f, 4f, 3f, 1.5f, 0f, -1f]),
        new("bass",      0f,    [7f, 6f, 5f, 3f, 1f, -1f, -2f, -3f, -4f, -4f]),
    ];

    public static int Count => All.Count;

    /// <summary>取预设；越界时回退到平坦。</summary>
    public static EqProfile ByIndex(int index) => All[Math.Clamp(index, 0, All.Count - 1)];
}
