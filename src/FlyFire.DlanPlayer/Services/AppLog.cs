using System.IO;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 通用诊断日志：写入 logs/app.log。用于记录硬解回退、断点续播等不影响主流程的事件，
/// 与投屏专用的 cast.log 分开，避免排查时混在一起。
/// </summary>
public static class AppLog
{
    private static readonly object Gate = new();

    public static void Write(string message)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FlyFire DLAN Player", "logs");
            Directory.CreateDirectory(dir);
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}";
            lock (Gate)
            {
                var path = Path.Combine(dir, "app.log");
                // 超过 1 MB 时截断为后半段，避免长期运行日志无限增长
                const long maxBytes = 1024 * 1024;
                if (File.Exists(path) && new FileInfo(path).Length > maxBytes)
                {
                    var text = File.ReadAllText(path);
                    var keepFrom = text.Length / 2;
                    var newline = text.IndexOf(Environment.NewLine, keepFrom, StringComparison.Ordinal);
                    File.WriteAllText(path, newline >= 0 ? text[(newline + Environment.NewLine.Length)..] : text[keepFrom..]);
                }
                File.AppendAllText(path, line);
            }
        }
        catch
        {
            // 日志失败不影响功能
        }
    }
}
