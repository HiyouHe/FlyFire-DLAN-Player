using System.IO;
using System.Net.Http;
using System.Text;
using System.Xml.Linq;
using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 通过 DLNA AVTransport SOAP 投屏：SetAVTransportURI + Play，并支持 Seek/Pause/Stop 用于指令同步。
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
    private readonly ISettingsService settings;
    private readonly ILocalizationService loc;

    public CastService(ISettingsService settings, ILocalizationService localization)
    {
        this.settings = settings;
        loc = localization;
    }

    // 局域网 DLNA 必须直连，禁用系统代理；超时按设置动态取值。
    // HttpClient 必须复用：投屏诊断每 15 秒一次、每次拖动进度条再来一次，
    // 每次 new + Dispose 会把 TIME_WAIT 堆满，长时间使用后投屏会突然"没反应"。
    // 注意：复用后绝不能改 Timeout —— HttpClient 一旦发过请求就锁死
    // （InvalidOperationException: This instance has already started one or more requests），
    // 所以这里固定为「无限」，每次请求用自己的 CTS 控制超时。
    private readonly HttpClient http = new(new SocketsHttpHandler
    {
        UseProxy = false,
        Proxy = null,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    })
    {
        Timeout = System.Threading.Timeout.InfiniteTimeSpan
    };

    private int SoapTimeoutSeconds => Math.Clamp(settings.SoapTimeoutSeconds, 3, 60);

    private CancellationTokenSource CreateSoapTimeout(CancellationToken outer)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        cts.CancelAfter(TimeSpan.FromSeconds(SoapTimeoutSeconds));
        return cts;
    }

    /// <summary>
    /// 发 SOAP 请求并统一处理超时。取消（含超时）与「用户主动取消」要区分开：
    /// 前者对用户是"设备没响应"，后者是正常的操作中断，不该报警。
    /// </summary>
    private async Task<HttpResponseMessage> SendCoreAsync(
        HttpRequestMessage request, string action, CancellationToken cancellationToken)
    {
        using var timeout = CreateSoapTimeout(cancellationToken);
        try
        {
            return await http.SendAsync(request, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            CastLog.Write($"SOAP {action} 超时（{SoapTimeoutSeconds}s）");
            throw new TimeoutException(loc.Get("DlnaTimeout", SoapTimeoutSeconds));
        }
    }

    public async Task CastAsync(
        DlanDevice device, MediaItem media, long startSeconds = 0,
        CancellationToken cancellationToken = default)
    {
        if (!device.CanCast)
            throw new InvalidOperationException(loc.Get("CastNoAvTransport"));
        if (string.IsNullOrWhiteSpace(media.Uri))
            throw new InvalidOperationException(loc.Get("CastNoUrl"));

        CastLog.Write($"投屏开始 device={device.Name} ip={device.IpAddress} uri={media.Uri} 起点={startSeconds}s 时长={media.DurationSeconds}s");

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

        // 起点对齐：部分渲染器在刚 Play 的瞬间会丢弃 Seek（还在缓冲），
        // 故先等接收端进入可定位状态，再发 Seek；若读回发现没对上，补一次。
        if (startSeconds > 0)
        {
            await Task.Delay(600, cancellationToken);
            await SeekAsync(device, startSeconds, cancellationToken);

            await Task.Delay(400, cancellationToken);
            var actual = await GetPositionSecondsAsync(device, cancellationToken);
            CastLog.Write($"起点校验 目标={startSeconds}s 读回={actual?.ToString() ?? "不支持"}s");
            if (actual is not null && Math.Abs(actual.Value - startSeconds) > 3)
            {
                CastLog.Write($"起点偏差>{3}s，补一次 Seek");
                await SeekAsync(device, startSeconds, cancellationToken);
            }
        }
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

    /// <summary>
    /// 停止并清空渲染端当前媒体：Stop → ClearQueue → SetAVTransportURI(空)。
    /// 每一步独立容错：设备不支持的动作记日志后跳过，保证不会因单步失败中断清理。
    /// </summary>
    public async Task StopAndClearAsync(DlanDevice device, CancellationToken cancellationToken = default)
    {
        var controlUrl = device.AvTransportControlUrl;
        var serviceType = GetServiceType(device);

        // 1) 停止当前播放
        var stopSent = false;
        try
        {
            await SendAsync(controlUrl, serviceType, "Stop", [("InstanceID", "0")], cancellationToken);
            stopSent = true;
        }
        catch (Exception ex)
        {
            CastLog.Write($"清空接收端 Stop 失败（继续）：{ex.Message}");
        }

        // 2) 读回验证：部分设备对 Stop 回 200 OK 却仍在播（假 OK），必须看真实状态
        await VerifyStoppedAsync(device, controlUrl, serviceType, stopSent, "Stop 后", cancellationToken);

        // 3) 清空播放队列（部分设备不支持此动作）
        try
        {
            await SendAsync(controlUrl, serviceType, "ClearQueue", [("InstanceID", "0")], cancellationToken);
            CastLog.Write("清空接收端 ClearQueue 成功");
        }
        catch (Exception ex)
        {
            CastLog.Write($"清空接收端 ClearQueue 不支持/失败（继续）：{ex.Message}");
        }

        // 4) 用空 URI + 空元数据覆盖，让接收端彻底清掉当前媒体信息与画面
        try
        {
            await SendAsync(controlUrl, serviceType, "SetAVTransportURI",
            [
                ("InstanceID", "0"),
                ("CurrentURI", string.Empty),
                ("CurrentURIMetaData", string.Empty)
            ], cancellationToken);
            CastLog.Write("清空接收端 SetAVTransportURI(空) 成功");
        }
        catch (Exception ex)
        {
            CastLog.Write($"清空接收端 SetAVTransportURI(空) 不支持/失败（继续）：{ex.Message}");
        }

        // 5) 再次读回：部分设备收到空 URI 反而恢复原 URI 播放，发现就补一次 Stop
        await VerifyStoppedAsync(device, controlUrl, serviceType, true, "空 URI 后", cancellationToken);
    }

    /// <summary>
    /// 读回 GetTransportInfo 验证接收端是否真的停下；不支持读取或状态非 PLAYING 时不补发。
    /// 只在明确读到 PLAYING 时补发一次 Stop，避免对设备反复发指令。
    /// </summary>
    private async Task VerifyStoppedAsync(
        DlanDevice device, string controlUrl, string serviceType, bool stopSent, string phase,
        CancellationToken cancellationToken)
    {
        try
        {
            // 给设备一点时间处理上一条 SOAP，立即读回可能还是旧状态
            await Task.Delay(300, cancellationToken);
            var state = await GetTransportStateAsync(device, cancellationToken);
            CastLog.Write($"{phase}读回 TransportState={state ?? "不支持"}");
            if (!stopSent || !IsPlayingState(state))
                return;

            CastLog.Write($"{phase}接收端仍 PLAYING，补发一次 Stop");
            await SendAsync(controlUrl, serviceType, "Stop", [("InstanceID", "0")], cancellationToken);
            await Task.Delay(300, cancellationToken);
            var after = await GetTransportStateAsync(device, cancellationToken);
            CastLog.Write($"{phase}补发 Stop 后读回 TransportState={after ?? "不支持"}");
        }
        catch (Exception ex)
        {
            CastLog.Write($"{phase}读回验证失败（继续）：{ex.Message}");
        }
    }

    private static bool IsPlayingState(string? state) =>
        string.Equals(state?.Trim(), "PLAYING", StringComparison.OrdinalIgnoreCase);

    /// <summary>读取 AVTransport 传输状态；设备不支持或解析失败返回 null。</summary>
    public async Task<string?> GetTransportStateAsync(
        DlanDevice device, CancellationToken cancellationToken = default)
    {
        try
        {
            var body = await SendAsync(device.AvTransportControlUrl, GetServiceType(device),
                "GetTransportInfo", [("InstanceID", "0")], cancellationToken);
            var state = ExtractTag(body, "CurrentTransportState");
            return string.IsNullOrWhiteSpace(state) ? null : state.Trim();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 读取渲染端 REL_TIME（当前播放位置）。不同设备返回格式不一（HH:MM:SS / H:MM:SS / 秒数），
    /// 解析失败返回 null，由调用方决定降级策略。
    /// </summary>
    public async Task<long?> GetPositionSecondsAsync(
        DlanDevice device, CancellationToken cancellationToken = default)
    {
        try
        {
            var body = await SendAsync(device.AvTransportControlUrl, GetServiceType(device),
                "GetPositionInfo", [("InstanceID", "0")], cancellationToken);
            var relTime = ExtractTag(body, "RelTime");
            return string.IsNullOrWhiteSpace(relTime) ? null : ParseClockToSeconds(relTime);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 读取接收端当前媒体的总时长（秒）。
    /// expectedUri 非空时必须确认设备报的就是这条媒体，否则返回 null：
    /// 设备刚切媒体时还会报上一条的 URI/时长（实测：投 2 分钟的片子读回上一部 2 小时片的 7341s，
    /// 也有读回 119s 的情况），宁可让调用方重试，也不能把错的总时长显示给用户。
    /// minSeconds 是本次投屏的起点秒数，读到的总时长小于起点说明绝对不是当前媒体，同样丢弃。
    /// </summary>
    public async Task<long?> GetMediaDurationSecondsAsync(
        DlanDevice device, string? expectedUri = null, long minSeconds = 0,
        CancellationToken cancellationToken = default)
    {
        // 1) GetPositionInfo：TrackDuration 跟随当前媒体，最可靠
        try
        {
            var body = await SendAsync(device.AvTransportControlUrl, GetServiceType(device),
                "GetPositionInfo", [("InstanceID", "0")], cancellationToken);
            var trackUri = ExtractTag(body, "TrackURI");
            if (!IsSameMedia(trackUri, expectedUri))
            {
                CastLog.Write($"读取时长跳过：设备还在报上一条媒体（TrackURI={(string.IsNullOrWhiteSpace(trackUri) ? "空" : trackUri)}）");
            }
            else
            {
                var trackDuration = ExtractTag(body, "TrackDuration");
                var parsed = string.IsNullOrWhiteSpace(trackDuration) ? null : ParseClockToSeconds(trackDuration);
                if (IsPlausibleDuration(parsed, minSeconds))
                    return parsed;
            }
        }
        catch
        {
            // 落到 GetMediaInfo
        }

        // 2) GetMediaInfo：部分设备 TrackDuration 给 NOT_IMPLEMENTED
        try
        {
            var body = await SendAsync(device.AvTransportControlUrl, GetServiceType(device),
                "GetMediaInfo", [("InstanceID", "0")], cancellationToken);
            var currentUri = ExtractTag(body, "CurrentURI");
            if (!IsSameMedia(currentUri, expectedUri))
            {
                CastLog.Write($"读取时长跳过（MediaInfo）：设备还在报上一条媒体（CurrentURI={(string.IsNullOrWhiteSpace(currentUri) ? "空" : currentUri)}）");
                return null;
            }

            var duration = ExtractTag(body, "MediaDuration") ?? ExtractTag(body, "CurrentMediaDuration");
            var parsed = string.IsNullOrWhiteSpace(duration) ? null : ParseClockToSeconds(duration);
            return IsPlausibleDuration(parsed, minSeconds) ? parsed : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>设备报的 URI 是否就是本次投屏的 URI；设备返回空视为「还没切过来」，按不匹配处理。</summary>
    private static bool IsSameMedia(string? reportedUri, string? expectedUri)
    {
        if (string.IsNullOrWhiteSpace(expectedUri))
            return true;
        if (string.IsNullOrWhiteSpace(reportedUri))
            return false;
        return string.Equals(reportedUri.Trim(), expectedUri.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>总时长必须大于 0，且不能小于本次投屏起点（否则是上一条媒体的时长）。</summary>
    private static bool IsPlausibleDuration(long? seconds, long minSeconds) =>
        seconds is > 0 && seconds > minSeconds;

    private static string? ExtractTag(string xml, string localName)    {
        var doc = XDocument.Parse(xml);
        return doc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == localName)?.Value;
    }

    private static long? ParseClockToSeconds(string text)
    {
        var value = text.Trim();
        // 纯秒数
        if (long.TryParse(value, out var seconds))
            return seconds;
        // H:MM:SS 或 HH:MM:SS
        var parts = value.Split(':');
        if (parts.Length == 3 &&
            int.TryParse(parts[0], out var h) &&
            int.TryParse(parts[1], out var m) &&
            double.TryParse(parts[2], out var s))
            return (long)Math.Round(h * 3600 + m * 60 + s);
        return null;
    }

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

    private async Task<string> SendAsync(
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

        // 超时交给本次请求的 CTS：共享客户端不能再改 Timeout（见字段注释）
        using var response = await SendCoreAsync(request, action, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            CastLog.Write($"SOAP {action} 失败 HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
            throw new InvalidOperationException(
                loc.Get("CastStatusFail", action, (int)response.StatusCode, response.ReasonPhrase ?? string.Empty));
        }
        if (body.Contains("<s:Fault", StringComparison.OrdinalIgnoreCase) ||
            body.Contains("SOAP-ENV:Fault", StringComparison.OrdinalIgnoreCase))
        {
            var fault = ExtractFault(body);
            CastLog.Write($"SOAP {action} 被拒绝：{fault}");
            throw new InvalidOperationException(loc.Get("CastRejected", fault));
        }
        CastLog.Write($"SOAP {action} ok");
        return body;
    }

    private string ExtractFault(string body)
    {
        var start = body.IndexOf("<faultstring", StringComparison.OrdinalIgnoreCase);
        if (start < 0)
            return loc.Get("CastSoapFault");
        var openEnd = body.IndexOf('>', start);
        var close = body.IndexOf("</faultstring", openEnd + 1, StringComparison.OrdinalIgnoreCase);
        if (openEnd < 0 || close < 0)
            return loc.Get("CastSoapFault");
        return body[(openEnd + 1)..close].Trim();
    }
}
