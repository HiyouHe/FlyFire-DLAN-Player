using Microsoft.Win32;

namespace FlyFire.DlanPlayer.Services;

public sealed class FileDialogService : IFileDialogService
{
    private readonly ILocalizationService loc;
    private readonly string mediaFilter;

    public FileDialogService(ILocalizationService localization, IFileAssociationService associations)
    {
        loc = localization;
        // 与文件关联共用同一份扩展名清单：声明支持的格式，打开对话框里都能选到
        mediaFilter = string.Join(";", associations.Extensions.Select(ext => "*" + ext));
    }

    public string? OpenMediaFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = loc.Get("OpenMediaTitle"),
            Filter = $"{loc.Get("MediaFilterLabel")}|{mediaFilter}|{loc.Get("AllFilesFilter")}|*.*",
            Multiselect = false,
            CheckFileExists = true
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? OpenSubtitleFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = loc.Get("SubtitleFileTitle"),
            Filter = $"{loc.Get("SubtitleFilterLabel")}|*.srt;*.ass;*.ssa;*.vtt|{loc.Get("AllFilesFilter")}|*.*",
            Multiselect = false,
            CheckFileExists = true
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
