using Microsoft.Win32;

namespace FlyFire.DlanPlayer.Services;

public sealed class FileDialogService : IFileDialogService
{
    public string? OpenMediaFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "打开本地媒体文件",
            Filter = "媒体文件|*.mp4;*.mkv;*.avi;*.mov;*.flv;*.ts;*.m2ts;*.mp3;*.flac;*.aac;*.wav;*.m4a;*.opus|所有文件|*.*",
            Multiselect = false,
            CheckFileExists = true
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
