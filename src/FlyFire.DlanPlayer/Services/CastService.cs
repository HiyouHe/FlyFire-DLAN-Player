using System.IO;
using System.Net.Http;
using System.Text;
using System.Xml.Linq;
using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 通过 DLNA AVTransport SOAP 投屏：SetAVTransportURI + Play，并支持 Seek/Pause/Stop 用于持续跟播。
/// 局域网直连（禁用系统代理），与发现/浏览服务保持一致。
/// </summary>
public sealed class CastService : ICastService
{
    private const string DefaultServiceType = "urn:schemas-upnp-org:service:AVTransport:1";
    private const string DefaultProtocolInfo =
        "http-get:*:video/mp4:DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=01700000000000000000000000000000";
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Didl = "urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Upnp = "urn:schemas-upnp-org:metadata-1-0/upnp/";

    private readonly HttpClient http = new(new HttpClientHandler { UseProxy = false, Proxy = null })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    public async Task CastAsync(
        DlanDevice device, MediaItem media, long startSeconds = 0,
        CancellationToken cancellationToken = default)
    {
        if (!device.CanCast)
            throw new InvalidOperationException("该设备没有提供 AVTransport 服务，无法投屏。");
        if (string.IsNullOrWhiteSpace(media.Uri))
            throw new InvalidOperationException("该媒体没有可投屏的网络地址。");

        var serviceType = GetServiceType(device);
        var metadata = BuildDidl(media);
        // XElement 会自行转义内容，传入的原始 XML 不能预先 Escape，
        // 否则设备拿到的是 &lt;DIDL-Lite... 文本，metadata 中的协议/宽高提示全部失效。
        await SendAsync(device.AvTransportControlUrl, serviceType, "SetAVTransportURI",
        [
            ("InstanceID", "0"),
            ("CurrentURI", media.Uri),
            ("CurrentURIMetaData", metadata)
        ], cancellationToken);

        await SendAsync(device.AvTransportControlUrl, serviceType, "Play",
        [
            ("InstanceID", "0"),
            ("Speed", "1")
        ], cancellationToken);

        // 起点对齐：部分渲染器要求先 Play 再 Seek 才接受 REL_TIME
        if (startSeconds > 0)
            await SeekAsync(device, startSeconds, cancellationToken);
    }

    public Task SeekAsync(DlanDevice device, long seconds, CancellationToken cancellationToken = default)
    {
        var target = TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(@"hh\:mm\:ss");
        return SendAsync(device.AvTransportControlUrl, GetServiceType(device), "Seek",
        [
            ("InstanceID", "0"),
            ("Unit", "REL_TIME"),
            ("Target", target)
        ], cancellationToken);
    }

    public Task PauseAsync(DlanDevice device, CancellationToken cancellationToken = default) =>
        SendAsync(device.AvTransportControlUrl, GetServiceType(device), "Pause",
        [("InstanceID", "0")], cancellationToken);

    public Task PlayAsync(DlanDevice device, CancellationToken cancellationToken = default) =>
        SendAsync(device.AvTransportControlUrl, GetServiceType(device), "Play",
        [("InstanceID", "0"), ("Speed", "1")], cancellationToken);

    public Task StopAsync(DlanDevice device, CancellationToken cancellationToken = default) =>
        SendAsync(device.AvTransportControlUrl, GetServiceType(device), "Stop",
        [("InstanceID", "0")], cancellationToken);

    private static string GetServiceType(DlanDevice device) =>
        string.IsNullOrWhiteSpace(device.AvTransportServiceType)
            ? DefaultServiceType
            : device.AvTransportServiceType;

    private static string BuildDidl(MediaItem media)
    {
        var mime = MimeFromMedia(media);
        var protocolInfo = string.IsNullOrWhiteSpace(media.ProtocolInfo) ||
            !media.ProtocolInfo.StartsWith("http-get:", StringComparison.OrdinalIgnoreCase)
                ? DefaultProtocolInfo.Replace("video/mp4", mime, StringComparison.Ordinal)
                : media.ProtocolInfo;

        var resAttributes = new List<object> { new XAttribute("protocolInfo", protocolInfo) };
        if (media.SizeBytes > 0)
            resAttributes.Add(new XAttribute("size", media.SizeBytes));
        if (media.DurationSeconds > 0)
            resAttributes.Add(new XAttribute("duration",
                TimeSpan.FromSeconds(media.DurationSeconds).ToString(@"hh\:mm\:ss")));
        if (media.Width > 0)
            resAttributes.Add(new XAttribute("width", media.Width));
        if (media.Height > 0)
            resAttributes.Add(new XAttribute("height", media.Height));

        var itemClass = mime.StartsWith("audio/", StringComparison.OrdinalIgnoreCase)
            ? "object.item.audioItem.musicTrack"
            : mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                ? "object.item.imageItem.photo"
                : "object.item.videoItem";

        var didl = new XElement(Didl + "DIDL-Lite",
            new XAttribute(XNamespace.Xmlns + "dc", Dc),
            new XAttribute(XNamespace.Xmlns + "upnp", Upnp),
            new XElement(Didl + "item",
                new XAttribute("id", string.IsNullOrWhiteSpace(media.ObjectId) ? "0" : media.ObjectId),
                new XAttribute("parentID", string.IsNullOrWhiteSpace(media.ParentId) ? "0" : media.ParentId),
                new XAttribute("restricted", "true"),
                new XElement(Dc + "title", media.Name),
                new XElement(Upnp + "class", itemClass),
                new XElement(Didl + "res", resAttributes.Append(media.Uri).ToArray())));

        return didl.ToString(SaveOptions.DisableFormatting);
    }

    private static string MimeFromMedia(MediaItem media)
    {
        if (!string.IsNullOrWhiteSpace(media.MimeType))
            return media.MimeType;
        var parts = media.ProtocolInfo.Split(':');
        if (parts.Length > 2 && !string.IsNullOrWhiteSpace(parts[2]))
            return parts[2];

        var extension = Path.GetExtension(media.Uri).ToLowerInvariant();
        return extension switch
        {
            ".mp4" or ".m4v" or ".m4a" => "video/mp4",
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
            _ => "application/octet-stream"
        };
    }

    private async Task SendAsync(
        string controlUrl, string serviceType, string action,
        IEnumerable<(string Name, string Value)> arguments,
        CancellationToken cancellationToken)
    {
        var args = arguments.Select(a => new XElement(a.Name, a.Value)).ToArray();
        var envelope = new XElement(Soap + "Envelope",
            new XElement(Soap + "Body",
                new XElement(XName.Get(action, serviceType), args)));

        using var request = new HttpRequestMessage(HttpMethod.Post, controlUrl)
        {
            Content = new StringContent(envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml")
        };
        request.Headers.TryAddWithoutValidation("SOAPAction", $"\"{serviceType}#{action}\"");
        request.Headers.TryAddWithoutValidation("User-Agent", $"FlyFire DLAN Player/{AppVersion.Display}");

        using var response = await http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"投屏 {action} 失败：设备返回 {(int)response.StatusCode} {response.ReasonPhrase}");
        if (body.Contains("<s:Fault", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("SOAP-ENV:Fault", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"投屏 {action} 被设备拒绝：{ExtractFault(body)}");
    }

    private static string ExtractFault(string body)
    {
        var start = body.IndexOf("<faultstring", StringComparison.OrdinalIgnoreCase);
        if (start < 0)
            return "设备返回 SOAP Fault";
        var openEnd = body.IndexOf('>', start);
        var close = body.IndexOf("</faultstring", openEnd + 1, StringComparison.OrdinalIgnoreCase);
        if (openEnd < 0 || close < 0)
            return "设备返回 SOAP Fault";
        return body[(openEnd + 1)..close].Trim();
    }
}
