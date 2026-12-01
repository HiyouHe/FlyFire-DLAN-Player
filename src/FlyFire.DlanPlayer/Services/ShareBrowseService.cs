using System.Net.Http;
using System.Text;
using System.Xml.Linq;
using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 通过 DLNA ContentDirectory SOAP Browse 读取设备的真实共享内容。
/// 支持容器（文件夹）逐级浏览；不返回任何示例条目。
/// </summary>
public sealed class ShareBrowseService : IShareBrowseService
{
    private const string DefaultServiceType = "urn:schemas-upnp-org:service:ContentDirectory:1";
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private static readonly XNamespace Didl = "urn:schemas-upnp-org:metadata-1-0/DIDL-Lite/";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Upnp = "urn:schemas-upnp-org:metadata-1-0/upnp/";
    private readonly ISettingsService settings;
    private readonly ILocalizationService loc;

    public ShareBrowseService(ISettingsService settings, ILocalizationService localization)
    {
        this.settings = settings;
        loc = localization;
    }

    // 局域网 DLNA 必须直连，禁用系统代理：否则 192.168 网段的 SOAP 请求会被送到代理并可能返回 403。
    // 超时按设置动态取值（HttpClient.Timeout 只在请求开始前读取，改设置后下一次请求即生效）。
    private HttpClient CreateHttp() => new(new HttpClientHandler { UseProxy = false, Proxy = null })
    {
        Timeout = TimeSpan.FromSeconds(Math.Clamp(settings.SoapTimeoutSeconds, 3, 60))
    };

    public async Task<IReadOnlyList<MediaItem>> GetSharesAsync(
        DlanDevice device, string objectId = "0", CancellationToken cancellationToken = default)
    {
        if (!device.CanBrowseShares)
            throw new InvalidOperationException(loc.Get("BrowseNoContentDir"));

        var serviceType = string.IsNullOrWhiteSpace(device.ContentDirectoryServiceType)
            ? DefaultServiceType
            : device.ContentDirectoryServiceType;
        var targetId = string.IsNullOrWhiteSpace(objectId) ? "0" : objectId;

        var envelope = new XElement(Soap + "Envelope",
            new XAttribute(XNamespace.Xmlns + "s", Soap),
            new XElement(Soap + "Body",
                new XElement(XName.Get("Browse", serviceType),
                    new XAttribute(XNamespace.Xmlns + "u", serviceType),
                    new XElement("ObjectID", targetId),
                    new XElement("BrowseFlag", "BrowseDirectChildren"),
                    new XElement("Filter", "*"),
                    new XElement("StartingIndex", "0"),
                    // 部分设备（如 FexNode）把 RequestedCount=0 当作「返回 0 条」而非规范的「全部」，
                    // 这里给一个足够大的值以兼容这类实现，具体大小由设置决定。
                    new XElement("RequestedCount", Math.Clamp(settings.BrowsePageSize, 100, 5000).ToString()),
                    new XElement("SortCriteria", string.Empty))));

        using var request = new HttpRequestMessage(HttpMethod.Post, device.ContentDirectoryControlUrl)
        {
            Content = new StringContent(envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml")
        };
        request.Headers.TryAddWithoutValidation("SOAPAction", $"\"{serviceType}#Browse\"");
        request.Headers.TryAddWithoutValidation("User-Agent", $"FlyFire DLAN Player/{AppVersion.Display}");

        using var http = CreateHttp();
        using var response = await http.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(
                loc.Get("BrowseFailStatus", (int)response.StatusCode, response.ReasonPhrase ?? string.Empty));

        var soap = XDocument.Parse(body);
        var result = soap.Descendants().FirstOrDefault(e => e.Name.LocalName == "Result")?.Value;
        if (string.IsNullOrWhiteSpace(result))
            throw new InvalidOperationException(loc.Get("BrowseInvalidResult"));

        var didl = XDocument.Parse(result);
        var items = new List<MediaItem>();

        foreach (var element in didl.Descendants())
        {
            if (element.Name.Namespace != Didl ||
                element.Name.LocalName is not ("item" or "container"))
                continue;

            var isContainer = element.Name.LocalName == "container";
            var classType = element.Element(Upnp + "class")?.Value.Trim() ?? string.Empty;
            if (!isContainer && !IsSupportedMedia(classType))
                continue;

            var resource = element.Elements(Didl + "res")
                .Select(res => new
                {
                    Url = res.Value.Trim(),
                    Protocol = (string?)res.Attribute("protocolInfo") ?? string.Empty,
                    Size = ParseLong((string?)res.Attribute("size")),
                    Duration = ParseDuration((string?)res.Attribute("duration")),
                    Width = ParseInt((string?)res.Attribute("width")),
                    Height = ParseInt((string?)res.Attribute("height"))
                })
                .FirstOrDefault(res => !string.IsNullOrWhiteSpace(res.Url) &&
                    (res.Protocol.StartsWith("http-get:", StringComparison.OrdinalIgnoreCase) ||
                     Uri.TryCreate(res.Url, UriKind.Absolute, out _)));

            var uri = resource?.Url ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(uri) && Uri.TryCreate(uri, UriKind.Relative, out _))
                uri = new Uri(new Uri(device.ContentDirectoryControlUrl), uri).AbsoluteUri;

            items.Add(new MediaItem
            {
                Name = element.Element(Dc + "title")?.Value.Trim()
                       ?? (isContainer ? loc.Get("UnnamedFolder") : loc.Get("ItemMedia")),
                Meta = BuildMeta(isContainer, classType, resource?.Protocol ?? string.Empty),
                Source = device.Name,
                Uri = isContainer ? string.Empty : uri,
                ObjectId = (string?)element.Attribute("id") ?? string.Empty,
                ParentId = (string?)element.Attribute("parentID") ?? string.Empty,
                DeviceUsn = device.Usn,
                IsContainer = isContainer,
                ProtocolInfo = resource?.Protocol ?? string.Empty,
                MimeType = MimeFromProtocol(resource?.Protocol ?? string.Empty),
                SizeBytes = resource?.Size ?? 0,
                DurationSeconds = resource?.Duration ?? 0,
                Width = resource?.Width ?? 0,
                Height = resource?.Height ?? 0
            });
        }

        device.ShareCount = items.Count;
        return items;
    }

    private static bool IsSupportedMedia(string classType) =>
        string.IsNullOrWhiteSpace(classType) ||
        classType.StartsWith("object.item.videoItem", StringComparison.OrdinalIgnoreCase) ||
        classType.StartsWith("object.item.audioItem", StringComparison.OrdinalIgnoreCase) ||
        classType.StartsWith("object.item.imageItem", StringComparison.OrdinalIgnoreCase) ||
        classType.StartsWith("object.item.", StringComparison.OrdinalIgnoreCase);

    private static long ParseLong(string? value) =>
        long.TryParse(value, out var result) ? result : 0;

    private static int ParseInt(string? value) =>
        int.TryParse(value, out var result) ? result : 0;

    private static long ParseDuration(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return 0;
        // DIDL duration 形如 HH:MM:SS（部分设备小时位不补零）
        if (TimeSpan.TryParse(value, out var span))
            return (long)span.TotalSeconds;
        return long.TryParse(value, out var seconds) ? seconds : 0;
    }

    private static string MimeFromProtocol(string protocol)
    {
        var parts = protocol.Split(':');
        return parts.Length > 2 ? parts[2] : string.Empty;
    }

    private string BuildMeta(bool isContainer, string classType, string protocol)
    {
        if (isContainer)
            return loc.Get("ItemFolder");

        var kind = classType switch
        {
            var value when value.StartsWith("object.item.videoItem", StringComparison.OrdinalIgnoreCase) => loc.Get("ItemVideo"),
            var value when value.StartsWith("object.item.audioItem", StringComparison.OrdinalIgnoreCase) => loc.Get("ItemAudio"),
            var value when value.StartsWith("object.item.imageItem", StringComparison.OrdinalIgnoreCase) => loc.Get("ItemImage"),
            _ => loc.Get("ItemMedia")
        };

        var format = protocol.Split(':').ElementAtOrDefault(2);
        return string.IsNullOrWhiteSpace(format) ? kind : $"{kind} · {format}";
    }
}
