using System.IO;
using System.Text.Json;
using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 播放列表持久化：把媒体引用存到 %LOCALAPPDATA%\FlyFire DLAN Player\playlist.json。
/// 只存可播放项（跳过文件夹），不存 IsPlaying 等运行态字段。
/// </summary>
public sealed class PlaylistService : IPlaylistService
{
    private static readonly string PlaylistPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FlyFire DLAN Player", "playlist.json");

    public string FilePath => PlaylistPath;

    public IReadOnlyList<MediaItem> Load()
    {
        try
        {
            if (!File.Exists(PlaylistPath))
                return [];
            var dtos = JsonSerializer.Deserialize<List<PlaylistItemDto>>(File.ReadAllText(PlaylistPath));
            if (dtos is null)
                return [];
            return dtos.Select(dto => new MediaItem
            {
                Name = dto.Name,
                Meta = dto.Meta,
                Source = dto.Source,
                Uri = dto.Uri,
                SlaveUri = dto.SlaveUri,
                ObjectId = dto.ObjectId,
                ParentId = dto.ParentId,
                DeviceUsn = dto.DeviceUsn,
                ProtocolInfo = dto.ProtocolInfo,
                MimeType = dto.MimeType,
                SizeBytes = dto.SizeBytes,
                DurationSeconds = dto.DurationSeconds,
                Width = dto.Width,
                Height = dto.Height
            }).Where(item => item.IsPlayable).ToList();
        }
        catch
        {
            return [];
        }
    }

    public void Save(IReadOnlyList<MediaItem> items)
    {
        try
        {
            var dir = Path.GetDirectoryName(PlaylistPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
            var dtos = items.Where(item => item.IsPlayable).Select(item => new PlaylistItemDto
            {
                Name = item.Name,
                Meta = item.Meta,
                Source = item.Source,
                Uri = item.Uri,
                SlaveUri = item.SlaveUri,
                ObjectId = item.ObjectId,
                ParentId = item.ParentId,
                DeviceUsn = item.DeviceUsn,
                ProtocolInfo = item.ProtocolInfo,
                MimeType = item.MimeType,
                SizeBytes = item.SizeBytes,
                DurationSeconds = item.DurationSeconds,
                Width = item.Width,
                Height = item.Height
            }).ToList();
            File.WriteAllText(PlaylistPath, JsonSerializer.Serialize(dtos, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // 写盘失败时保持内存态，不影响本次运行
        }
    }

    private sealed class PlaylistItemDto
    {
        public string Name { get; set; } = string.Empty;
        public string Meta { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;
        public string Uri { get; set; } = string.Empty;
        public string SlaveUri { get; set; } = string.Empty;
        public string ObjectId { get; set; } = string.Empty;
        public string ParentId { get; set; } = string.Empty;
        public string DeviceUsn { get; set; } = string.Empty;
        public string ProtocolInfo { get; set; } = string.Empty;
        public string MimeType { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public long DurationSeconds { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
    }
}
