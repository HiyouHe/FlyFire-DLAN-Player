using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 解析 SRT / VTT / ASS(SSA) 三种常见外挂字幕，供第二条字幕叠加层使用。
/// 只做“取时间轴上的文本”这一件事，不处理排版特效（ASS 的花字会被剥成纯文本）。
/// </summary>
public sealed class SecondarySubtitleService : ISecondarySubtitleService
{
    private static readonly Regex TimeTagRegex = new(@"\d{1,2}:\d{2}:\d{2}[.,]\d{1,3}", RegexOptions.Compiled);
    private static readonly Regex AssOverrideRegex = new(@"\{[^}]*\}", RegexOptions.Compiled);

    private readonly List<(double Start, double End, string Text)> cues = [];

    public bool IsLoaded => cues.Count > 0;
    public string FileName { get; private set; } = string.Empty;
    public int CueCount => cues.Count;

    public bool Load(string path)
    {
        Unload();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return false;

        try
        {
            var text = ReadTextAuto(path);
            var extension = Path.GetExtension(path).ToLowerInvariant();
            var parsed = extension is ".ass" or ".ssa" ? ParseAss(text) : ParseSrtOrVtt(text);
            if (parsed.Count == 0)
                return false;

            parsed.Sort((a, b) => a.Start.CompareTo(b.Start));
            cues.AddRange(parsed);
            FileName = Path.GetFileName(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public string? TextAt(long seconds)
    {
        if (cues.Count == 0)
            return null;

        // 二分找到最后一条开始时间 <= 当前进度的字幕，再往前找仍覆盖当前点的那条。
        // 不能因为某条 cue.End 过早就 break：字幕按 Start 排序，更早的字幕可能持续更久（重叠/特效字幕）。
        var index = FindLastStarted(seconds);
        for (var i = index; i >= 0; i--)
        {
            var cue = cues[i];
            if (seconds >= cue.Start && seconds <= cue.End)
                return cue.Text;
            // 往前最多退三条，覆盖重叠字幕与尾部抖动即可
            if (index - i > 3)
                break;
        }
        return null;
    }

    public void Unload()
    {
        cues.Clear();
        FileName = string.Empty;
    }

    private int FindLastStarted(long seconds)
    {
        var low = 0;
        var high = cues.Count - 1;
        var result = -1;
        while (low <= high)
        {
            var mid = (low + high) / 2;
            if (cues[mid].Start <= seconds)
            {
                result = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }
        return result;
    }

    private static List<(double Start, double End, string Text)> ParseSrtOrVtt(string text)
    {
        var result = new List<(double, double, string)>();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var buffer = new List<string>();
        double start = -1, end = -1;

        void Flush()
        {
            if (start < 0 || end <= start)
            {
                buffer.Clear();
                return;
            }
            var body = string.Join(" ", buffer).Trim();
            if (body.Length > 0)
                result.Add((start, end, body));
            buffer.Clear();
            start = -1;
            end = -1;
        }

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Contains("-->", StringComparison.Ordinal))
            {
                Flush();
                var matches = TimeTagRegex.Matches(line);
                if (matches.Count >= 2)
                {
                    start = ParseClock(matches[0].Value);
                    end = ParseClock(matches[1].Value);
                }
                continue;
            }

            // 空行结束一条字幕；序号行、WEBVTT 头、NOTE 注释都跳过
            if (line.Length == 0)
            {
                Flush();
                continue;
            }
            if (line.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("NOTE", StringComparison.OrdinalIgnoreCase))
                continue;
            if (start < 0 && int.TryParse(line, out _))
                continue;

            if (start >= 0)
                buffer.Add(line);
        }
        Flush();
        return result;
    }

    private static List<(double Start, double End, string Text)> ParseAss(string text)
    {
        var result = new List<(double, double, string)>();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        // 按 [Events] 里的 Format 行定位 Start / End / Text 的列号，不同字幕组写法不一致
        var startIndex = 1;
        var endIndex = 2;
        var textIndex = 9;

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase) && line.Contains("Text", StringComparison.OrdinalIgnoreCase))
            {
                var fields = line["Format:".Length..].Split(',');
                for (var i = 0; i < fields.Length; i++)
                {
                    var name = fields[i].Trim();
                    if (name.Equals("Start", StringComparison.OrdinalIgnoreCase)) startIndex = i;
                    else if (name.Equals("End", StringComparison.OrdinalIgnoreCase)) endIndex = i;
                    else if (name.Equals("Text", StringComparison.OrdinalIgnoreCase)) textIndex = i;
                }
                continue;
            }

            if (!line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
                continue;

            var parts = line["Dialogue:".Length..].Split(',');
            if (parts.Length <= Math.Max(textIndex, Math.Max(startIndex, endIndex)))
                continue;

            var start = ParseClock(parts[startIndex].Trim());
            var end = ParseClock(parts[endIndex].Trim());
            if (end <= start)
                continue;

            var body = string.Join(",", parts.Skip(textIndex));
            body = AssOverrideRegex.Replace(body, string.Empty)
                .Replace("\\N", " ", StringComparison.Ordinal)
                .Replace("\\n", " ", StringComparison.Ordinal)
                .Replace("\\h", " ", StringComparison.Ordinal)
                .Trim();
            if (body.Length == 0)
                continue;

            result.Add((start, end, body));
        }
        return result;
    }

    /// <summary>
    /// 按内容判断编码读字幕：老字幕大量是 GBK/GB18030（国内字幕组），
    /// 以前直接 File.ReadAllText（UTF-8）读进来就是满屏乱码。
    /// 顺序：BOM → 严格 UTF-8 校验 → GB18030 → 退回宽松 UTF-8。
    /// </summary>
    private static string ReadTextAuto(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length == 0)
            return string.Empty;

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        try
        {
            // throwOnInvalidBytes：字节序列不合法就抛，正好用来区分 UTF-8 与非 UTF-8
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                return Encoding.GetEncoding("GB18030").GetString(bytes);
            }
            catch (Exception ex)
            {
                AppLog.Write($"字幕按 GB18030 解码失败，退回 UTF-8：{ex.Message}");
                return Encoding.UTF8.GetString(bytes);
            }
        }
    }

    /// <summary>把 "00:01:23,456" / "0:01:23.45" / VTT 的 "00:12.500" 解析成秒。</summary>
    private static double ParseClock(string value)
    {
        var normalized = value.Replace(',', '.');
        var pieces = normalized.Split(':');
        // SRT/ASS 为 3 段（时:分:秒），WebVTT 允许 2 段（分:秒）
        if (pieces.Length is < 2 or > 3)
            return -1;

        if (!double.TryParse(pieces[^2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes) ||
            !double.TryParse(pieces[^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
            return -1;

        double hours = 0;
        if (pieces.Length == 3 &&
            !double.TryParse(pieces[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out hours))
            return -1;

        return hours * 3600 + minutes * 60 + seconds;
    }
}
