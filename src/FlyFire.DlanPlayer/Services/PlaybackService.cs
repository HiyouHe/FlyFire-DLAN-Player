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
    public event Action? EndReached;

    private string libraryPath = string.Empty;
    private string decodeMode = "auto";
    private int gpuAdapterIndex = -1;
    private string[] currentArgs = [];

    /// <summary>当前生效的解码参数描述，供界面显示。</summary>
    public string DecodeInfo => $"avcodec-hw={decodeMode}" +
        (gpuAdapterIndex >= 0 ? $" · adapter={gpuAdapterIndex}" : " · adapter=自动");

    public void Initialize(string libraryPath, string decodeMode = "auto", int gpuAdapterIndex = -1)
    {
        if (string.IsNullOrWhiteSpace(libraryPath))
            return;

        this.libraryPath = libraryPath;
        this.decodeMode = string.IsNullOrWhiteSpace(decodeMode) ? "auto" : decodeMode;
        this.gpuAdapterIndex = gpuAdapterIndex;

        lock (CoreLock)
        {
            if (!coreInitialized)
            {
                Core.Initialize(libraryPath);
                coreInitialized = true;
            }
        }

        // 已初始化时：解码参数未变则跳过，变了则重建内核后立即生效
        if (mediaPlayer is not null)
        {
            var args = BuildArgs();
            if (args.SequenceEqual(currentArgs))
                return;
            RebuildCore();
            return;
        }

        BuildCore();
    }

    /// <summary>按当前设置重建 LibVLC + MediaPlayer（切换解码器/显卡后立即生效）。</summary>
    private void RebuildCore()
    {
        mediaPlayer?.Dispose();
        libVlc?.Dispose();
        mediaPlayer = null;
        libVlc = null;
        BuildCore();
    }

    private void BuildCore()
    {
        currentArgs = BuildArgs();
        libVlc = new LibVLC(currentArgs);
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
        mediaPlayer.EndReached += (_, _) =>
        {
            StateChanged?.Invoke();
            EndReached?.Invoke();
        };
    }

    private string[] BuildArgs()
    {
        var args = new List<string> { "--no-video-title-show", "--no-qt-privacy-ask" };

        // 硬解后端：auto(让 libVLC 自选) / d3d11va / dxva2 / none(纯软解)
        switch (decodeMode.ToLowerInvariant())
        {
            case "d3d11va":
                args.Add("--avcodec-hw=d3d11va");
                break;
            case "dxva2":
                args.Add("--avcodec-hw=dxva2");
                break;
            case "none":
                args.Add("--avcodec-hw=none");
                break;
            default:
                args.Add("--avcodec-hw=any");
                break;
        }

        // 显卡适配器：仅 D3D11 输出路径支持，指定时同时锁定 vout 为 direct3d11
        if (gpuAdapterIndex >= 0)
        {
            args.Add("--vout=direct3d11");
            args.Add($"--direct3d11-adapter={gpuAdapterIndex}");
        }

        return args.ToArray();
    }

    public void Play(MediaItem item)
    {
        if (item is null || string.IsNullOrWhiteSpace(item.Uri))
        {
            Stop();
            return;
        }

        PlayFile(item.Uri, item.SlaveUri);
    }

    public void PlayFile(string path, string slavePath = "")
    {
        if (!IsInitialized || libVlc is null || mediaPlayer is null ||
            string.IsNullOrWhiteSpace(path))
            return;

        // 不再在 UI 线程同步 Stop + Dispose：libVLC 的 Stop()/Dispose() 会等待解码线程退出，
        // 网络流/大文件切换时可能长时间阻塞 UI；MediaPlayer.Media setter 自身会释放旧 Media，
        // 无需手动 Dispose。直接换 Media 即可，让切换异步完成。
        var media = new Media(libVlc, new Uri(path));
        // DASH 站点（B站等）视频/音频分离：把音频流作为从属输入一起加载，否则只有画面没有声音。
        if (!string.IsNullOrWhiteSpace(slavePath))
            media.AddOption($":input-slave={slavePath}");
        mediaPlayer.Media = media;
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
            // 时长未知（Length<=0，部分网络流）时不再把目标钳到 0，否则跳转永远回到开头。
            var length = ToSeconds(mediaPlayer.Length);
            var seconds = length > 0
                ? Math.Clamp(value, 0, length)
                : Math.Max(0, value);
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

    /// <summary>静音状态：投屏时本地保持播放但静音，用户可手动恢复。</summary>
    public bool IsMuted
    {
        get => mediaPlayer?.Mute ?? false;
        set
        {
            if (mediaPlayer is not null)
                mediaPlayer.Mute = value;
        }
    }

    /// <summary>用 libVLC 解析本地文件，取视频轨宽高与时长（同步，最多等 3 秒）。</summary>
    public (bool HasVideo, int Width, int Height, long DurationSeconds) ProbeMedia(string path)
    {
        if (libVlc is null || string.IsNullOrWhiteSpace(path))
            return (false, 0, 0, 0);

        try
        {
            using var media = new Media(libVlc, new Uri(path));
            media.Parse(MediaParseOptions.ParseLocal, 3000);
            var duration = media.Duration > 0 ? media.Duration / 1000 : 0;
            foreach (var track in media.Tracks)
            {
                if (track.TrackType != TrackType.Video)
                    continue;
                var width = (int)track.Data.Video.Width;
                var height = (int)track.Data.Video.Height;
                return (width > 0 && height > 0, width, height, duration);
            }
            return (false, 0, 0, duration);
        }
        catch
        {
            return (false, 0, 0, 0);
        }
    }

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
