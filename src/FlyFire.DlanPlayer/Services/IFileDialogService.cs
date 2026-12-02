namespace FlyFire.DlanPlayer.Services;

public interface IFileDialogService
{
    string? OpenMediaFile();

    /// <summary>选择外挂字幕文件（srt / ass / ssa / vtt）。</summary>
    string? OpenSubtitleFile();
}
