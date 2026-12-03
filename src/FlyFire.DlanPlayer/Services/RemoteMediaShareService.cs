using System.IO;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 主程序侧的共享代理：不再自己监听端口，而是把文件登记到常驻的「投屏共享进程」。
/// 这样主程序关掉之后，电视仍在从那个进程拉流，片子能一路播到片尾。
/// </summary>
public sealed class RemoteMediaShareService : ILocalMediaShareService
{
    public int Port => ShareServerHost.Port;

    public string? ShareFile(string localPath, string deviceIp)
    {
        if (string.IsNullOrWhiteSpace(localPath) || !File.Exists(localPath))
            return null;

        if (!ShareServerHost.EnsureRunning(out var port))
        {
            CastLog.Write($"本地共享失败：投屏共享进程未就绪（{Path.GetFileName(localPath)}）");
            return null;
        }

        var host = LocalMediaShareService.PickHostAddress(deviceIp);
        if (string.IsNullOrWhiteSpace(host))
        {
            CastLog.Write("本地共享失败：没有可用的局域网地址");
            return null;
        }

        var token = Guid.NewGuid().ToString("N");
        var reply = ShareServerHost.Send($"ADD {token} {Path.GetFullPath(localPath)}");
        if (reply is null || !reply.StartsWith("OK", StringComparison.OrdinalIgnoreCase))
        {
            CastLog.Write($"本地共享失败：共享进程拒绝登记（{reply ?? "无应答"}）");
            return null;
        }

        // URL 带扩展名，渲染器可据此判断封装格式
        var extension = Path.GetExtension(localPath);
        return $"http://{host}:{port}/media/{token}{extension}";
    }

    public void Release(string? url)
    {
        var token = ExtractToken(url);
        if (token is null)
            return;
        ShareServerHost.Send($"REMOVE {token}");
    }

    public void ReleaseAll()
    {
        ShareServerHost.Send("CLEAR");
    }

    private static string? ExtractToken(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return null;
        const string marker = "/media/";
        var idx = url.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return null;
        var segment = url[(idx + marker.Length)..];
        segment = segment.Split('?', '/')[0];
        var dot = segment.IndexOf('.');
        return dot >= 0 ? segment[..dot] : segment;
    }

    /// <summary>共享进程按设计常驻（用户手动结束），本服务 Dispose 时不动它。</summary>
    public void Dispose()
    {
    }
}
