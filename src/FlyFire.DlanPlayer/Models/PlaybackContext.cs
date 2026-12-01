namespace FlyFire.DlanPlayer.Models;

/// <summary>
/// 当前播放的来源上下文。上一条/下一条与自动播完只在「本次播放所属序列」里取项，
/// 避免磁盘播放列表或别的来源抢走切集序列。
/// </summary>
public enum PlaybackContext
{
    /// <summary>尚未开播。</summary>
    None = 0,

    /// <summary>设备共享内容（右栏共享列表 MediaItems）。</summary>
    Share = 1,

    /// <summary>用户主动攒的播放列表（右栏播放列表 PlaylistItems）。</summary>
    Playlist = 2,

    /// <summary>本地文件：单文件序列，播完停住。</summary>
    Local = 3,

    /// <summary>地址栏网络媒体：单条序列，播完停住。</summary>
    Url = 4
}
