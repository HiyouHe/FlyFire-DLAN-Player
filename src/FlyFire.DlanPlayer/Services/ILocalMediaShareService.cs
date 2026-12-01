namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 把本地文件通过局域网 HTTP 分享出去，供 DLNA 渲染器拉取播放。
/// 仅在本机监听，选与目标设备同网段的地址，程序退出时释放。
/// </summary>
public interface ILocalMediaShareService : IDisposable
{
    /// <summary>
    /// 注册一个本地文件并返回渲染器可访问的 HTTP 地址。
    /// </summary>
    /// <param name="localPath">本地文件绝对路径</param>
    /// <param name="deviceIp">目标投屏设备 IP，用于选择同网段本机地址</param>
    /// <returns>形如 http://192.168.x.x:port/media/{token} 的地址；失败返回 null</returns>
    string? ShareFile(string localPath, string deviceIp);

    /// <summary>释放某次分享（按返回的 URL 匹配）。</summary>
    void Release(string? url);

    /// <summary>释放全部分享。</summary>
    void ReleaseAll();

    /// <summary>当前监听端口；未启动为 0。</summary>
    int Port { get; }
}
