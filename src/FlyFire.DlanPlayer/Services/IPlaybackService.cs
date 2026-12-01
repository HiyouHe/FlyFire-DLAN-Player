using FlyFire.DlanPlayer.Models;
using LibVLCSharp.Shared;

namespace FlyFire.DlanPlayer.Services;

public interface IPlaybackService
{
    bool IsInitialized { get; }
    MediaPlayer? MediaPlayer { get; }
    void Initialize(string libraryPath, string decodeMode = "auto", int gpuAdapterIndex = -1);
    string DecodeInfo { get; }
    void Play(MediaItem item);
    void PlayFile(string path, string slavePath = "");
    void PlayPause();
    void Stop();
    long Time { get; set; }
    long Length { get; }
    int Volume { get; set; }
    float Rate { get; set; }
    bool IsPlaying { get; }
    bool IsMuted { get; set; }
    /// <summary>探测本地媒体宽高与时长，用于投屏 DIDL 元数据。</summary>
    (bool HasVideo, int Width, int Height, long DurationSeconds) ProbeMedia(string path);
    string? CurrentAudioDeviceId { get; }
    IReadOnlyList<AudioDeviceOption> GetAudioDevices();
    void SetAudioDevice(string? deviceId);
    void ReleaseMedia();
    event Action? StateChanged;
    event Action<long, long>? TimeChanged;
    /// <summary>当前媒体自然播放结束时触发（工作线程，订阅方需自行 Dispatcher）。</summary>
    event Action? EndReached;
}
