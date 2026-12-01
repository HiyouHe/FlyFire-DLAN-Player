namespace FlyFire.DlanPlayer.Models;

/// <summary>
/// 播放模式，作用于当前播放序列（播放列表非空时用播放列表，否则退回设备共享列表）。
/// </summary>
public enum PlayMode
{
    /// <summary>列表循环：自动播完切下一条，末尾绕回第一条（默认）。</summary>
    ListLoop = 0,

    /// <summary>顺序：自动播完切下一条，末尾停住。</summary>
    Sequential = 1,

    /// <summary>单曲循环：播完重播当前；上下条仍可手动切换。</summary>
    SingleLoop = 2,

    /// <summary>随机：自动播完随机抽一条，尽量避开当前。</summary>
    Shuffle = 3
}
