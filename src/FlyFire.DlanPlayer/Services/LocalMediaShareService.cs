using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 用 TcpListener 实现的局域网 HTTP 媒体分享服务：
/// 把本地文件映射为 http://本机IP:端口/media/{token}，供 DLNA 渲染器 SetAVTransportURI 拉取。
/// 支持 Range 请求以便渲染器拖动进度；避免 HttpListener 需管理员配置 URL ACL 的坑。
/// </summary>
public sealed class LocalMediaShareService : ILocalMediaShareService, IDisposable
{
    private readonly ConcurrentDictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource cts = new();
    private readonly TcpListener listener;
    private readonly Task acceptLoop;
    private readonly string[] boundAddresses;
    private readonly int port;
    private bool disposed;

    public int Port => port;

    public LocalMediaShareService()
    {
        listener = new TcpListener(IPAddress.Any, 0); // 端口 0 = 由系统分配空闲端口
        listener.Start();
        port = ((IPEndPoint)listener.LocalEndpoint).Port;
        boundAddresses = GetLocalIPv4Addresses();
        acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public string? ShareFile(string localPath, string deviceIp)
    {
        if (string.IsNullOrWhiteSpace(localPath) || !File.Exists(localPath))
            return null;

        var host = PickHostAddress(deviceIp);
        if (string.IsNullOrWhiteSpace(host))
            return null;

        var token = Guid.NewGuid().ToString("N");
        files[token] = Path.GetFullPath(localPath);
        // URL 带扩展名可让渲染器从地址直接判断格式，避免只靠 Content-Type 猜错宽高/解码方式
        var extension = Path.GetExtension(localPath);
        return $"http://{host}:{port}/media/{token}{extension}";
    }

    public void Release(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;
        var marker = "/media/";
        var idx = url.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return;
        var token = ExtractToken(url[(idx + marker.Length)..]);
        files.TryRemove(token, out _);
    }

    public void ReleaseAll() => files.Clear();

    /// <summary>从 /media/{token}.ext 中取回纯 token（URL 带扩展名便于渲染器识别格式）。</summary>
    private static string ExtractToken(string segment)
    {
        var token = segment.Split('?', '/')[0];
        var dot = token.IndexOf('.');
        return dot >= 0 ? token[..dot] : token;
    }

    /// <summary>优先选与设备同网段的本机地址，否则退回到第一个可用局域网地址。</summary>
    private string? PickHostAddress(string deviceIp)
    {
        if (boundAddresses.Length == 0)
            return null;

        if (IPAddress.TryParse(deviceIp, out var deviceAddr))
        {
            var deviceBytes = deviceIp.Split('.');
            if (deviceBytes.Length == 4)
            {
                foreach (var address in boundAddresses)
                {
                    var parts = address.Split('.');
                    // 同 /24 网段优先（前三个字节一致）
                    if (parts.Length == 4 && parts[0] == deviceBytes[0] &&
                        parts[1] == deviceBytes[1] && parts[2] == deviceBytes[2])
                        return address;
                }
            }
        }

        return boundAddresses.FirstOrDefault(a => !a.StartsWith("127.", StringComparison.Ordinal));
    }

    private static string[] GetLocalIPv4Addresses()
    {
        var addresses = new List<string>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;

                foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                    if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                        addresses.Add(unicast.Address.ToString());
            }
        }
        catch (NetworkInformationException)
        {
            // 忽略，退回空列表
        }
        return addresses.ToArray();
    }

    private async Task AcceptLoopAsync()
    {
        while (!cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cts.Token);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { continue; }

            _ = Task.Run(() => HandleClientAsync(client));
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        try
        {
            using (client)
            {
                var stream = client.GetStream();
                var request = await ReadRequestAsync(stream);
                if (string.IsNullOrWhiteSpace(request))
                    return;

                var firstLine = request.Split('\n')[0].Trim();
                var parts = firstLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || !parts[0].Equals("GET", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteResponseAsync(stream, "400 Bad Request", null, null);
                    return;
                }

                var path = parts[1];
                const string marker = "/media/";
                var idx = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                var token = idx < 0 ? string.Empty : ExtractToken(path[(idx + marker.Length)..]);
                if (!files.TryGetValue(token, out var filePath) || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                {
                    await WriteResponseAsync(stream, "404 Not Found", null, null);
                    return;
                }

                var range = ParseRange(request);
                await ServeFileAsync(stream, filePath, range);
            }
        }
        catch
        {
            // 渲染器可能中途断开连接，忽略单个请求异常
        }
    }

    private static async Task<string> ReadRequestAsync(NetworkStream stream)
    {
        using var buffer = new MemoryStream();
        var temp = new byte[4096];
        while (buffer.Length < 64 * 1024)
        {
            var read = await stream.ReadAsync(temp.AsMemory(0, temp.Length));
            if (read <= 0)
                break;
            buffer.Write(temp, 0, read);
            var text = Encoding.ASCII.GetString(buffer.ToArray());
            if (text.Contains("\r\n\r\n", StringComparison.Ordinal) ||
                text.Contains("\n\n", StringComparison.Ordinal))
                return text;
        }
        return Encoding.ASCII.GetString(buffer.ToArray());
    }

    private static (long? Start, long? End)? ParseRange(string request)
    {
        foreach (var line in request.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                continue;
            var value = trimmed["Range:".Length..].Trim();
            if (!value.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
                continue;
            var rangePart = value["bytes=".Length..];
            var dash = rangePart.IndexOf('-');
            if (dash < 0)
                return null;
            long? start = null, end = null;
            if (dash > 0 && long.TryParse(rangePart[..dash], out var s))
                start = s;
            if (dash < rangePart.Length - 1 && long.TryParse(rangePart[(dash + 1)..], out var e))
                end = e;
            return (start, end);
        }
        return null;
    }

    private static async Task ServeFileAsync(NetworkStream stream, string filePath, (long? Start, long? End)? range)
    {
        var info = new FileInfo(filePath);
        var length = info.Length;
        long start = 0, end = length - 1;

        if (range is not null && length > 0)
        {
            var suffixOnly = range.Value.Start is null && range.Value.End is long;
            if (suffixOnly)
            {
                // Range: bytes=-500 = 只要最后 500 字节。以前被当成 0-500，
                // 渲染器"拖到末尾"会拿到文件开头，表现为卡住或直接结束。
                var tail = Math.Clamp(range.Value.End!.Value, 1, Math.Max(1, length));
                start = length - tail;
                end = length - 1;
            }
            else
            {
                if (range.Value.Start is long s && s >= length)
                {
                    // 起点越界必须回 416，钳成 1 字节会让播放器算出错误的时长/进度
                    await WriteResponseAsync(stream,
                        $"416 Range Not Satisfiable\r\nContent-Range: bytes */{length}", null, null);
                    return;
                }

                if (range.Value.Start is long s2)
                    start = Math.Max(0, s2);
                if (range.Value.End is long e)
                    end = Math.Clamp(e, start, Math.Max(0, length - 1));
            }
        }

        var contentLength = length == 0 ? 0 : end - start + 1;
        var status = range is null ? "200 OK" : "206 Partial Content";
        var mime = ContentType(filePath);
        var headers = new StringBuilder();
        headers.Append("HTTP/1.1 ").Append(status).Append("\r\n");
        headers.Append("Content-Type: ").Append(mime).Append("\r\n");
        headers.Append("Content-Length: ").Append(contentLength).Append("\r\n");
        headers.Append("Accept-Ranges: bytes\r\n");
        // DLNA 渲染器（尤其老三星/LG、部分功放）会校验这几个头，缺了直接拒绝拉流
        headers.Append("transferMode.dlna.org: Streaming\r\n");
        headers.Append("contentFeatures.dlna.org: ").Append(BuildContentFeatures(mime)).Append("\r\n");
        if (range is not null && length > 0)
            headers.Append("Content-Range: bytes ").Append(start).Append('-').Append(end)
                   .Append('/').Append(length).Append("\r\n");
        headers.Append("Connection: close\r\n\r\n");

        var headerBytes = Encoding.ASCII.GetBytes(headers.ToString());
        await stream.WriteAsync(headerBytes);

        if (contentLength <= 0)
            return;

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        fs.Seek(start, SeekOrigin.Begin);
        var buffer = new byte[64 * 1024];
        long remaining = contentLength;
        while (remaining > 0)
        {
            var toRead = (int)Math.Min(buffer.Length, remaining);
            var read = await fs.ReadAsync(buffer.AsMemory(0, toRead));
            if (read <= 0)
                break;
            await stream.WriteAsync(buffer.AsMemory(0, read));
            remaining -= read;
        }
    }

    private static async Task WriteResponseAsync(NetworkStream stream, string status, string? contentType, string? body)
    {
        var content = body ?? string.Empty;
        var headers = new StringBuilder();
        headers.Append("HTTP/1.1 ").Append(status).Append("\r\n");
        if (contentType is not null)
            headers.Append("Content-Type: ").Append(contentType).Append("\r\n");
        headers.Append("Content-Length: ").Append(Encoding.UTF8.GetByteCount(content)).Append("\r\n");
        headers.Append("Connection: close\r\n\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(headers.ToString()));
        if (content.Length > 0)
            await stream.WriteAsync(Encoding.UTF8.GetBytes(content));
    }

    /// <summary>
    /// DLNA contentFeatures 串：OP=01 表示支持 Range 随机定位，CI=0 表示不转码，
    /// FLAGS 用标准 streaming 位。渲染器据此决定能否拖动进度。
    /// </summary>
    private static string BuildContentFeatures(string mime) =>
        $"DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=01700000000000000000000000000000;DLNA.ORG_PN={PnForMime(mime)}";

    private static string PnForMime(string mime) => mime switch
    {
        "video/mp4" => "AVC_MP4_MP_SD_AAC_MULT5",
        "video/mpeg" => "MPEG_PS_PAL",
        "video/x-matroska" => string.Empty,
        "audio/mpeg" => "MP3",
        "audio/mp4" => "AAC_ISO_320",
        "audio/wav" => "LPCM",
        _ => string.Empty
    };

    private static string ContentType(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".mp4" => "video/mp4",
            ".m4v" => "video/x-m4v",
            ".mkv" => "video/x-matroska",
            ".avi" => "video/x-msvideo",
            ".mov" => "video/quicktime",
            ".wmv" => "video/x-ms-wmv",
            ".flv" => "video/x-flv",
            ".webm" => "video/webm",
            ".ts" => "video/mp2t",
            ".mp3" => "audio/mpeg",
            ".wav" => "audio/wav",
            ".flac" => "audio/flac",
            ".aac" => "audio/aac",
            ".ogg" => "audio/ogg",
            ".m4a" => "audio/mp4",
            _ => "application/octet-stream"
        };
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        cts.Cancel();
        try { listener.Stop(); } catch { }
        try { acceptLoop.Wait(TimeSpan.FromSeconds(1)); } catch { }
        files.Clear();
        cts.Dispose();
    }
}
