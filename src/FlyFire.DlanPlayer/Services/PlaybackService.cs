using FlyFire.DlanPlayer.Models;
using LibVLCSharp.Shared;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 基于 libVLC 的真实播放服务。本地文件与 DLNA 网络地址均由 libVLC 解码播放。
/// </summary>
public sealed class PlaybackService : IPlaybackService, IDisposable
{
    private static readonly object CoreLock = new();
    private static bool coreInitialized;

    private LibVLC? libVlc;
    private MediaPlayer? mediaPlayer;
    private int volume = 70;

    public bool IsInitialized => mediaPlayer is not null;
    public MediaPlayer? MediaPlayer => mediaPlayer;

    public event Action? StateChanged;
    public event Action<long, long>? TimeChanged;

    public void Initialize(string libraryPath)
    {
        if (mediaPlayer is not null || string.IsNullOrWhiteSpace(libraryPath))
            return;

        lock (CoreLock)
        {
            if (!coreInitialized)
            {
                Core.Initialize(libraryPath);
                coreInitialized = true;
            }
        }

        libVlc = new LibVLC("--no-video-title-show", "--no-qt-privacy-ask");
        mediaPlayer = new MediaPlayer(libVlc)
        {
            Volume = volume
        };

        // libVLC 的 Time/Length 单位是毫秒，界面统一按秒显示与拖动，必须在这里换算。
        mediaPlayer.TimeChanged += (_, e) =>
            TimeChanged?.Invoke(ToSeconds(e.Time), ToSeconds(mediaPlayer.Length));
        mediaPlayer.LengthChanged += (_, e) =>
            TimeChanged?.Invoke(ToSeconds(mediaPlayer.Time), ToSeconds(e.Length));
        mediaPlayer.Playing += (_, _) => StateChanged?.Invoke();
        mediaPlayer.Paused += (_, _) => StateChanged?.Invoke();
        mediaPlayer.Stopped += (_, _) => StateChanged?.Invoke();
        mediaPlayer.EndReached += (_, _) => StateChanged?.Invoke();
    }

    public void Play(MediaItem item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Uri))
        {
            Stop();
            return;
        }

        PlayFile(item.Uri);
    }

    public void PlayFile(string path)
    {
        if (!IsInitialized || libVlc is null || mediaPlayer is null ||
            string.IsNullOrWhiteSpace(path))
            return;

        // 不再在 UI 线程同步 Stop + Dispose：libVLC 的 Stop()/Dispose() 会等待解码线程退出，
        // 网络流/大文件切换时可能长时间阻塞 UI；MediaPlayer.Media setter 自身会释放旧 Media，
        // 无需手动 Dispose。直接换 Media 即可，让切换异步完成。
        mediaPlayer.Media = new Media(libVlc, new Uri(path));
        mediaPlayer.Play();
        StateChanged?.Invoke();
    }

    public void PlayPause()
    {
        if (mediaPlayer is null)
            return;

        if (mediaPlayer.IsPlaying)
            mediaPlayer.Pause();
        else if (mediaPlayer.Media is not null)
            mediaPlayer.Play();

        StateChanged?.Invoke();
    }

    public void Stop()
    {
        if (mediaPlayer is null)
            return;
        mediaPlayer.Stop();
        ReleaseMedia();
        TimeChanged?.Invoke(0, 0);
        StateChanged?.Invoke();
    }

    /// <summary>释放当前 Media 对象，避免停止后仍占用网络/文件句柄与缓存。</summary>
    public void ReleaseMedia()
    {
        if (mediaPlayer is null)
            return;
        mediaPlayer.Stop();
        var media = mediaPlayer.Media;
        mediaPlayer.Media = null;
        media?.Dispose();
    }

    /// <summary>秒。写入时换算成 libVLC 需要的毫秒。</summary>
    public long Time
    {
        get => ToSeconds(mediaPlayer?.Time ?? 0);
        set
        {
            if (mediaPlayer is null)
                return;
            var seconds = Math.Clamp(value, 0, Math.Max(0, ToSeconds(mediaPlayer.Length)));
            mediaPlayer.Time = seconds * 1000;
        }
    }

    /// <summary>秒。总时长未知（libVLC 返回负值）时按 0 处理。</summary>
    public long Length => ToSeconds(mediaPlayer?.Length ?? 0);

    private static long ToSeconds(long milliseconds) => milliseconds <= 0 ? 0 : milliseconds / 1000;

    public int Volume
    {
        get => mediaPlayer?.Volume ?? volume;
        set
        {
            volume = value;
            if (mediaPlayer is not null)
                mediaPlayer.Volume = value;
        }
    }

    public bool IsPlaying => mediaPlayer?.IsPlaying ?? false;

    public string? CurrentAudioDeviceId => mediaPlayer?.OutputDevice;

    public IReadOnlyList<AudioDeviceOption> GetAudioDevices()
    {
        if (mediaPlayer is null)
            return [];

        try
        {
            return mediaPlayer.AudioOutputDeviceEnum
                .Select(d => new AudioDeviceOption(d.DeviceIdentifier, d.Description))
                .ToList();
        }
        catch
        {
            // 某些音频输出模块不支持枚举设备，返回空列表即可（仍可用系统默认）
            return [];
        }
    }

    public void SetAudioDevice(string? deviceId)
    {
        if (mediaPlayer is null)
            return;

        // module 传 null 表示使用当前音频输出模块，deviceId 为 null 时恢复系统默认
        mediaPlayer.SetOutputDevice(deviceId!, null!);
    }

    public float Rate
    {
        get => mediaPlayer?.Rate ?? 1f;
        set
        {
            if (mediaPlayer is not null && value > 0)
                mediaPlayer.SetRate(value);
        }
    }

    public void Dispose()
    {
        mediaPlayer?.Dispose();
        libVlc?.Dispose();
    }
}
