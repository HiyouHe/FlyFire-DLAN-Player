namespace FlyFire.DlanPlayer.Models;

/// <summary>
/// 一条播放历史：记录上次看到的位置，下次打开同一媒体时从这里续播。
/// 只保存“值得续播”的位置（开头几秒、结尾几十秒不留断点）。
/// </summary>
public sealed class PlaybackHistoryEntry
{
    public string Uri { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public long PositionSeconds { get; set; }
    public long DurationSeconds { get; set; }
    public DateTime LastPlayedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>观看进度百分比（0-100）；时长未知时为 0。</summary>
    public int ProgressPercent =>
        DurationSeconds <= 0 ? 0 : (int)Math.Clamp(PositionSeconds * 100 / DurationSeconds, 0, 100);

    /// <summary>是否值得续播：位置在 5 秒之后，且距结尾仍有 20 秒以上（时长未知时只看前者）。</summary>
    public bool CanResume =>
        PositionSeconds >= 5 && (DurationSeconds <= 0 || DurationSeconds - PositionSeconds >= 20);
}
