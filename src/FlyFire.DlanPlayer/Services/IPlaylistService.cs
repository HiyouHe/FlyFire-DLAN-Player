using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>播放列表持久化：单一固定文件，保存用户攒的媒体引用。</summary>
public interface IPlaylistService
{
    /// <summary>从磁盘加载播放列表；文件不存在或损坏时返回空列表。</summary>
    IReadOnlyList<MediaItem> Load();

    /// <summary>把当前播放列表写入磁盘。</summary>
    void Save(IReadOnlyList<MediaItem> items);

    /// <summary>播放列表文件的完整路径，供界面显示。</summary>
    string FilePath { get; }
}
