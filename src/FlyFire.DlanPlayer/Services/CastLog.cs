using System.IO;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 投屏诊断日志：独立写入 logs/cast.log，记录关键 SOAP 动作与接收端进度，
/// 用于排查「接收端自行停止」「进度不同步」等问题。仅记录，不影响投屏行为。
/// </summary>
public static class CastLog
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
                File.AppendAllText(Path.Combine(dir, "cast.log"), line);
        }
        catch
        {
            // 诊断日志失败不影响投屏
        }
    }
}
