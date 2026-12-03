using FlyFire.DlanPlayer.Models;
using LibVLCSharp.Shared;

namespace FlyFire.DlanPlayer.Services;

public interface IPlaybackService
{
    bool IsInitialized { get; }
    MediaPlayer? MediaPlayer { get; }

    /// <summary>
    /// 初始化/重建播放内核。解码模式、显卡、音频滤镜任一变化都会重建，重建后立即生效。
    /// </summary>
    /// <param name="audioDeviceId">期望的音频输出设备 ID；null/空表示系统默认。</param>
    void Initialize(
        string libraryPath,
        string decodeMode = "auto",
        int gpuAdapterIndex = -1,
        bool eqEnabled = false,
        int eqPresetIndex = 0,
        bool volumeNormalize = false,
        string? audioDeviceId = null);

    string DecodeInfo { get; }

    /// <summary>当前实际生效的解码模式（硬解失败自动降级后会变）。</summary>
    string DecodeMode { get; }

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
    (bool HasVideo, int Width, int Height, long DurationSeconds) ProbeMedia(string path, int timeoutMs = 3000);

    string? CurrentAudioDeviceId { get; }
    IReadOnlyList<AudioDeviceOption> GetAudioDevices();
    void SetAudioDevice(string? deviceId);
    void ReleaseMedia();

    /// <summary>加载外挂字幕（SRT/ASS/VTT），加载后立即切到该轨。</summary>
    bool AddExternalSubtitle(string path);

    /// <summary>可用字幕轨（含“关闭”，Id=-1）。</summary>
    IReadOnlyList<SubtitleTrackOption> GetSubtitleTracks();

    void SetSubtitleTrack(int id);

    /// <summary>当前字幕轨（-1=关闭）。</summary>
    int SubtitleTrack { get; }

    /// <summary>字幕延迟，毫秒；正数表示字幕延后出现。</summary>
    long SubtitleDelayMs { get; set; }

    event Action? StateChanged;
    event Action<long, long>? TimeChanged;

    /// <summary>当前媒体自然播放结束时触发（工作线程，订阅方需自行 Dispatcher）。</summary>
    event Action? EndReached;

    /// <summary>硬解失败自动降级后触发（参数为新的解码模式）。</summary>
    event Action<string>? DecodeFallback;
}
