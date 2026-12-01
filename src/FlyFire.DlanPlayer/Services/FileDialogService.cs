using Microsoft.Win32;

namespace FlyFire.DlanPlayer.Services;

public sealed class FileDialogService : IFileDialogService
{
    private readonly ILocalizationService loc;

    public FileDialogService(ILocalizationService localization)
    {
        loc = localization;
    }

    public string? OpenMediaFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = loc.Get("OpenMediaTitle"),
            Filter = $"{loc.Get("MediaFilterLabel")}|*.mp4;*.mkv;*.avi;*.mov;*.flv;*.ts;*.m2ts;*.mp3;*.flac;*.aac;*.wav;*.m4a;*.opus|{loc.Get("AllFilesFilter")}|*.*",
            Multiselect = false,
            CheckFileExists = true
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
