namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 第二条字幕（双字幕用）。主字幕由 libVLC 直接烧在画面上，
/// 这里解析一份外挂字幕文件，按播放进度在 WPF 叠加层上再画一条，
/// 因此可以主字幕看外语、次字幕看中文，或反过来。
/// </summary>
public interface ISecondarySubtitleService
{
    /// <summary>是否已载入字幕文件。</summary>
    bool IsLoaded { get; }

    /// <summary>当前载入的文件名（未载入时为空）。</summary>
    string FileName { get; }

    /// <summary>解析出的字幕条数。</summary>
    int CueCount { get; }

    /// <summary>载入字幕文件（支持 .srt / .vtt / .ass / .ssa）。</summary>
    bool Load(string path);

    /// <summary>取该时间点应显示的文本；没有则返回 null。</summary>
    string? TextAt(long seconds);

    void Unload();
}
