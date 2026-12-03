using System.IO;
using System.Text.Json;
using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 播放历史存储：JSON 落在 %LOCALAPPDATA%\FlyFire DLAN Player\history.json。
/// 键是归一化后的 URI（本地路径不区分大小写、统一分隔符），保证同一文件不同写法能命中同一条断点。
/// 写盘做了节流：连续记录位置时不每次落盘，最多 8 秒一次，另外提供 Flush 强制写。
/// </summary>
public sealed class PlaybackHistoryService : IPlaybackHistoryService
{
    private const int MaxEntries = 200;
    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(8);

    private static readonly string HistoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FlyFire DLAN Player", "history.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly object gate = new();
    private readonly Dictionary<string, PlaybackHistoryEntry> entries = new(StringComparer.Ordinal);
    private DateTime lastSaveUtc = DateTime.MinValue;
    private bool dirty;

    public PlaybackHistoryService()
    {
        Load();
    }

    public int Count
    {
        get
        {
            lock (gate)
                return entries.Count;
        }
    }

    public PlaybackHistoryEntry? Find(string uri)
    {
        var key = Normalize(uri);
        if (key.Length == 0)
            return null;

        lock (gate)
        {
            if (!entries.TryGetValue(key, out var entry))
                return null;
            return entry.CanResume ? entry : null;
        }
    }

    public void Record(string uri, string name, long positionSeconds, long durationSeconds)
    {
        var key = Normalize(uri);
        if (key.Length == 0)
            return;

        lock (gate)
        {
            var resumable = positionSeconds >= 5 && (durationSeconds <= 0 || durationSeconds - positionSeconds >= 20);
            if (!resumable)
            {
                if (entries.Remove(key))
                    dirty = true;
                SaveIfDue();
                return;
            }

            entries[key] = new PlaybackHistoryEntry
            {
                Uri = uri,
                Name = string.IsNullOrWhiteSpace(name) ? uri : name,
                PositionSeconds = positionSeconds,
                DurationSeconds = durationSeconds,
                LastPlayedUtc = DateTime.UtcNow
            };

            // 超出上限时丢最旧的，避免文件无限增长
            if (entries.Count > MaxEntries)
            {
                foreach (var stale in entries
                             .OrderByDescending(kv => kv.Value.LastPlayedUtc)
                             .Skip(MaxEntries)
                             .Select(kv => kv.Key)
                             .ToList())
                    entries.Remove(stale);
            }

            dirty = true;
            SaveIfDue();
        }
    }

    public void ClearPosition(string uri)
    {
        var key = Normalize(uri);
        if (key.Length == 0)
            return;

        lock (gate)
        {
            if (!entries.Remove(key))
                return;
            dirty = true;
            SaveIfDue();
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            if (entries.Count == 0)
                return;
            entries.Clear();
            dirty = true;
            Save();
        }
    }

    public IReadOnlyList<PlaybackHistoryEntry> Recent(int count)
    {
        lock (gate)
        {
            return entries.Values
                .OrderByDescending(e => e.LastPlayedUtc)
                .Take(Math.Max(0, count))
                .ToList();
        }
    }

    public void Flush()
    {
        lock (gate)
        {
            if (!dirty)
                return;
            Save();
        }
    }

    private void SaveIfDue()
    {
        if (!dirty || DateTime.UtcNow - lastSaveUtc < SaveInterval)
            return;
        Save();
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(HistoryPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(HistoryPath, JsonSerializer.Serialize(entries.Values.ToList(), JsonOptions));
            dirty = false;
            lastSaveUtc = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            // 写盘失败也要更新时间戳：否则 dirty 一直为真，每次 Record 都同步重试会卡住 UI
            lastSaveUtc = DateTime.UtcNow;
            AppLog.Write($"播放历史写盘失败（下次节流后再试）：{ex.Message}");
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(HistoryPath))
                return;
            var loaded = JsonSerializer.Deserialize<List<PlaybackHistoryEntry>>(File.ReadAllText(HistoryPath));
            if (loaded is null)
                return;
            foreach (var entry in loaded)
            {
                var key = Normalize(entry.Uri);
                if (key.Length == 0)
                    continue;
                entries[key] = entry;
            }
        }
        catch
        {
            // 文件损坏时从空历史开始，不影响启动
        }
    }

    /// <summary>
    /// 归一化媒体标识：URL 去掉末尾斜杠并按小写比较；本地路径统一成反斜杠小写形式。
    /// 同一个文件用 D:\a.mp4 与 d:/a.mp4 打开时会命中同一条断点。
    /// </summary>
    private static string Normalize(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri))
            return string.Empty;

        var text = uri.Trim();
        if (text.Contains("://", StringComparison.Ordinal))
            return text.TrimEnd('/').ToLowerInvariant();
        return text.Replace('/', '\\').TrimEnd('\\').ToLowerInvariant();
    }
}
