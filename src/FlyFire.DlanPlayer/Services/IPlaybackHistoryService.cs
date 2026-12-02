using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>播放历史与断点续播的持久化接口。</summary>
public interface IPlaybackHistoryService
{
    /// <summary>已记录的条目数。</summary>
    int Count { get; }

    /// <summary>查某个媒体的断点；没有记录或位置不值得续播时返回 null。</summary>
    PlaybackHistoryEntry? Find(string uri);

    /// <summary>
    /// 记录位置。position 太靠前（<5s）或太靠结尾（剩余<20s）时清除断点，
    /// 避免下次打开又从头/末尾续播。
    /// </summary>
    void Record(string uri, string name, long positionSeconds, long durationSeconds);

    /// <summary>清除某个媒体的断点（播完时调用）。</summary>
    void ClearPosition(string uri);

    /// <summary>清空全部历史。</summary>
    void Clear();

    /// <summary>按最近播放时间倒序取前 count 条。</summary>
    IReadOnlyList<PlaybackHistoryEntry> Recent(int count);

    /// <summary>立即落盘（退出、停止播放时调用）。</summary>
    void Flush();
}
