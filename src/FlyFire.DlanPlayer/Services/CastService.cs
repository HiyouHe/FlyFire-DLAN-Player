using System.Net.Http;
using System.Security;
using System.Text;
using System.Xml.Linq;
using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 通过 DLNA AVTransport SOAP SetAVTransportURI + Play 实现投屏。
/// 局域网直连（禁用系统代理），与发现/浏览服务保持一致。
/// </summary>
public sealed class CastService : ICastService
{
    private const string DefaultServiceType = "urn:schemas-upnp-org:service:AVTransport:1";
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Didl = "urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Upnp = "urn:schemas-upnp-org:metadata-1-0/upnp/";

    private readonly HttpClient http = new(new HttpClientHandler { UseProxy = false, Proxy = null })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    public async Task CastAsync(
        DlanDevice device, MediaItem media, CancellationToken cancellationToken = default)
    {
        if (!device.CanCast)
            throw new InvalidOperationException("该设备没有提供 AVTransport 服务，无法投屏。");
        if (string.IsNullOrWhiteSpace(media.Uri))
            throw new InvalidOperationException("该媒体没有可投屏的网络地址。");

        var serviceType = string.IsNullOrWhiteSpace(device.AvTransportServiceType)
            ? DefaultServiceType
            : device.AvTransportServiceType;

        var metadata = BuildDidl(media);
        await SendAsync(device.AvTransportControlUrl, serviceType, "SetAVTransportURI",
        [
            ("InstanceID", "0"),
            ("CurrentURI", SecurityElement.Escape(media.Uri) ?? media.Uri),
            ("CurrentURIMetaData", SecurityElement.Escape(metadata) ?? metadata)
        ], cancellationToken);

        await SendAsync(device.AvTransportControlUrl, serviceType, "Play",
        [
            ("InstanceID", "0"),
            ("Speed", "1")
        ], cancellationToken);
    }

    private static string BuildDidl(MediaItem media)
    {
        var didl = new XElement(Didl + "DIDL-Lite",
            new XAttribute(XNamespace.Xmlns + "dc", Dc),
            new XAttribute(XNamespace.Xmlns + "upnp", Upnp),
            new XElement(Didl + "item",
                new XAttribute("id", string.IsNullOrWhiteSpace(media.ObjectId) ? "0" : media.ObjectId),
                new XAttribute("parentID", string.IsNullOrWhiteSpace(media.ParentId) ? "0" : media.ParentId),
                new XAttribute("restricted", "true"),
                new XElement(Dc + "title", media.Name),
                new XElement(Upnp + "class", "object.item.videoItem"),
                new XElement(Didl + "res", media.Uri)));

        // XElement 序列化时会自动转义；SOAP Body 内嵌 XML 需要再作为文本写入
        return didl.ToString(SaveOptions.DisableFormatting);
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
