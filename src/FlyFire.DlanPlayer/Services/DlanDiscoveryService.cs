using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 基于 SSDP 的真实 DLNA 设备发现。
/// 保留所有响应的设备（含没有可用服务的设备，用于"仅知道设备存在"），
/// 并标注是否提供 ContentDirectory（可浏览共享）/ AVTransport（可投屏）。
/// 不返回任何示例设备。
/// </summary>
public sealed class DlanDiscoveryService : IDlanDiscoveryService
{
    private const string MulticastAddress = "239.255.255.250";
    private const int MulticastPort = 1900;
    private static readonly TimeSpan DefaultSearchWindow = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ResendInterval = TimeSpan.FromSeconds(3);
    private readonly ISettingsService settings;
    private readonly ILocalizationService localization;

    public DlanDiscoveryService(ISettingsService settings, ILocalizationService localization)
    {
        this.settings = settings;
        this.localization = localization;
    }
    private static readonly string[] SearchTargets =
    [
        "urn:schemas-upnp-org:device:MediaServer:1",
        "urn:schemas-upnp-org:device:MediaServer:2",
        "ssdp:all"
    ];

    public Task<IReadOnlyList<DlanDevice>> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        var window = TimeSpan.FromSeconds(Math.Clamp(settings.DiscoveryWindowSeconds, 2, 30));
        return DiscoverAsync(window, cancellationToken);
    }

    public async Task<IReadOnlyList<DlanDevice>> DiscoverAsync(
        TimeSpan searchWindow, CancellationToken cancellationToken = default)
    {
        var found = new Dictionary<string, DlanDevice>(StringComparer.OrdinalIgnoreCase);
        var multicastEndPoint = new IPEndPoint(IPAddress.Parse(MulticastAddress), MulticastPort);

        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 0));

        // 关键：不要对组播地址调用 Connect —— 那样 ReceiveAsync 只接收来自该终点的包，
        // 而 DLNA 设备的响应是单播回本机临时端口，会被全部过滤掉，导致"发现不到设备"。
        // 用带终点参数的 SendAsync 发送，接收端保持不过滤。
        var localAddresses = GetLocalIPv4Addresses();
        var lastSend = DateTime.MinValue;

        async Task SendMSearchAsync()
        {
            foreach (var target in SearchTargets)
            {
                var request = Encoding.ASCII.GetBytes(
                    "M-SEARCH * HTTP/1.1\r\n" +
                    $"HOST: {MulticastAddress}:{MulticastPort}\r\n" +
                    "MAN: \"ssdp:discover\"\r\n" +
                    "MX: 3\r\n" +
                    $"ST: {target}\r\n" +
                    "\r\n");

                var sent = false;
                // 多网卡：逐个指定组播出站接口，覆盖设备在其他网段的情况
                foreach (var local in localAddresses)
                {
                    try
                    {
                        udp.Client.SetSocketOption(
                            SocketOptionLevel.IP, SocketOptionName.MulticastInterface,
                            local.GetAddressBytes());
                    }
                    catch (SocketException)
                    {
                        // 接口不支持指定时退回系统默认路由
                    }

                    try
                    {
                        await udp.SendAsync(request.AsMemory(), multicastEndPoint, cancellationToken);
                        sent = true;
                    }
                    catch (SocketException)
                    {
                        // 该网卡发送失败，继续下一张
                    }
                }

                if (!sent)
                {
                    try
                    {
                        await udp.SendAsync(request.AsMemory(), multicastEndPoint, cancellationToken);
                    }
                    catch (SocketException)
                    {
                        // 无可用网络接口，交由超时结束
                    }
                }
            }

            lastSend = DateTime.UtcNow;
        }

        await SendMSearchAsync();

        // 局域网 DLNA 必须直连，禁用系统代理：否则 192.168 网段的 HTTP 请求会被送到代理并可能返回 403。
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false, Proxy = null })
        {
            Timeout = TimeSpan.FromSeconds(4)
        };
        var deadline = DateTime.UtcNow + searchWindow;

        while (DateTime.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
        {
            // 窗口期内周期性重发，降低设备错过 M-SEARCH 的概率
            if (DateTime.UtcNow - lastSend >= ResendInterval)
                await SendMSearchAsync();

            using var receiveTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            receiveTimeout.CancelAfter(500);

            UdpReceiveResult result;
            try
            {
                result = await udp.ReceiveAsync(receiveTimeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                continue;
            }
            catch (SocketException)
            {
                continue;
            }

            var message = Encoding.UTF8.GetString(result.Buffer);
            var location = GetHeader(message, "LOCATION") ?? string.Empty;
            var usn = GetHeader(message, "USN") ?? string.Empty;
            // 没有 LOCATION 的响应也代表网络上存在设备，用 USN 去重后保留
            var key = string.IsNullOrWhiteSpace(location) ? usn : location;
            if (string.IsNullOrWhiteSpace(key) || found.ContainsKey(key))
                continue;

            var device = await TryCreateDeviceAsync(
                http, location, usn, result.RemoteEndPoint.Address.ToString(), cancellationToken);
            if (device is not null)
                found[key] = device;
        }

        return found.Values
            .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<IPAddress> GetLocalIPv4Addresses()
    {
        var addresses = new List<IPAddress>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;

                foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                        addresses.Add(unicast.Address);
                }
            }
        }
        catch (NetworkInformationException)
        {
            // 拿不到网卡列表时退回默认路由
        }

        return addresses;
    }

    private async Task<DlanDevice?> TryCreateDeviceAsync(
        HttpClient http, string location, string usnHeader, string host, CancellationToken cancellationToken)
    {
        XDocument? doc = null;
        if (!string.IsNullOrWhiteSpace(location))
        {
            try
            {
                doc = XDocument.Parse(await http.GetStringAsync(location, cancellationToken));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // 描述文件不可达或格式不合法：仍保留设备（仅知道它存在），但没有可用服务。
            }
        }

        var elements = doc?.Descendants() ?? Enumerable.Empty<XElement>();

        // 放宽匹配：部分厂商的 serviceType 写法不完全一致，只要包含 ContentDirectory 即可
        var service = elements
            .FirstOrDefault(e => e.Name.LocalName == "service" &&
                (FindValue(e, "serviceType") ?? string.Empty)
                    .Contains("ContentDirectory", StringComparison.OrdinalIgnoreCase));

        // 投屏渲染器可能只有 AVTransport 而没有 ContentDirectory
        var avService = elements
            .FirstOrDefault(e => e.Name.LocalName == "service" &&
                (FindValue(e, "serviceType") ?? string.Empty)
                    .Contains("AVTransport", StringComparison.OrdinalIgnoreCase));

        var serviceType = service is null ? string.Empty : FindValue(service, "serviceType") ?? string.Empty;
        var controlUrl = service is null ? string.Empty : FindValue(service, "controlURL") ?? string.Empty;

        var baseUrl = doc is null ? null : FindValue(doc, "URLBase");
        var baseUri = Uri.TryCreate(baseUrl, UriKind.Absolute, out var parsedBase)
            ? parsedBase
            : Uri.TryCreate(location, UriKind.Absolute, out var parsedLocation)
                ? parsedLocation
                : new Uri($"http://{host}/");

        var avType = avService is null ? string.Empty : FindValue(avService, "serviceType") ?? string.Empty;
        var avControl = avService is null ? string.Empty : FindValue(avService, "controlURL") ?? string.Empty;

        var friendlyName = doc is null ? null : FindValue(doc, "friendlyName");
        var name = friendlyName
            ?? (string.IsNullOrWhiteSpace(usnHeader) ? host : usnHeader.Split("::", 2)[0]);

        var device = new DlanDevice
        {
            Name = name,
            IpAddress = host,
            Location = location,
            Usn = (doc is null ? null : FindValue(doc, "UDN"))
                ?? (string.IsNullOrWhiteSpace(usnHeader) ? location : usnHeader),
            ModelName = doc is null ? string.Empty : FindValue(doc, "modelName") ?? string.Empty,
            ContentDirectoryServiceType = serviceType,
            ContentDirectoryControlUrl = string.IsNullOrWhiteSpace(controlUrl)
                ? string.Empty
                : ResolveUrl(baseUri, controlUrl),
            AvTransportServiceType = avType,
            AvTransportControlUrl = string.IsNullOrWhiteSpace(avControl)
                ? string.Empty
                : ResolveUrl(baseUri, avControl),
            IsOnline = true,
            ShareCount = 0
        };
        device.AttachLocalizer(localization);
        return device;
    }

    private static string ResolveUrl(Uri baseUri, string value)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var absolute))
            return absolute.AbsoluteUri;

        return new Uri(baseUri, value).AbsoluteUri;
    }

    private static string? FindValue(XContainer container, string localName) =>
        container.Descendants()
            .FirstOrDefault(e => string.Equals(e.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase))
            ?.Value.Trim();

    private static string? GetHeader(string message, string name)
    {
        var match = Regex.Match(message, $"^{name}\\s*:\\s*(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Multiline);
        return match.Success ? match.Groups[1].Value.Trim() : null;
    }
}
