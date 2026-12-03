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

    /// <summary>硬解回退链：d3d11va → dxva2 → 软解。auto 失败直接落软解（再猜一次容易白等）。</summary>
    private static readonly Dictionary<string, string> FallbackChain = new()
    {
        ["d3d11va"] = "dxva2",
        ["dxva2"] = "none",
        ["auto"] = "none"
    };

    private LibVLC? libVlc;
    private MediaPlayer? mediaPlayer;
    private int volume = 70;

    // —— 期望状态：内核重建（切解码器/显卡/EQ/硬解回退）后必须原样恢复，否则静音、倍速、字幕会丢失 ——
    private float desiredRate = 1f;
    private bool desiredMute;
    private int desiredSpu = -1;
    private long desiredSpuDelay;
    private string? desiredAudioDevice;
    private readonly List<string> externalSubtitles = [];
    private int stateGeneration;

    public bool IsInitialized => mediaPlayer is not null;
    public MediaPlayer? MediaPlayer => mediaPlayer;

    public event Action? StateChanged;
    public event Action<long, long>? TimeChanged;
    public event Action? EndReached;

    /// <summary>硬解失败自动降级后触发（参数为新的解码模式），供界面同步设置并提示。</summary>
    public event Action<string>? DecodeFallback;

    private string libraryPath = string.Empty;
    private string decodeMode = "auto";
    private int gpuAdapterIndex = -1;
    private string[] currentArgs = [];

    // 均衡器与音量标准化：libVLC 的 audio-filter 是实例级参数，改动需重建内核
    private bool eqEnabled;
    private int eqPresetIndex;
    private bool volumeNormalize;
    private Equalizer? currentEqualizer;

    // 硬解回退 / 重建后回跳位置所需的上下文
    private string lastUri = string.Empty;
    private string lastSlave = string.Empty;
    private int fallbackAttempts;
    private int fallbackBusy;
    private System.Threading.Timer? videoWatchdog;
    private System.Threading.Timer? restoreTimer;

    /// <summary>当前生效的解码参数描述，供界面显示。</summary>
    public string DecodeInfo => $"avcodec-hw={decodeMode}" +
        (gpuAdapterIndex >= 0 ? $" · adapter={gpuAdapterIndex}" : " · adapter=自动");

    /// <summary>当前解码模式（硬解回退后会变），供界面同步。</summary>
    public string DecodeMode => decodeMode;

    public void Initialize(
        string libraryPath,
        string decodeMode = "auto",
        int gpuAdapterIndex = -1,
        bool eqEnabled = false,
        int eqPresetIndex = 0,
        bool volumeNormalize = false,
        string? audioDeviceId = null)
    {
        if (string.IsNullOrWhiteSpace(libraryPath))
            return;

        this.libraryPath = libraryPath;
        this.decodeMode = string.IsNullOrWhiteSpace(decodeMode) ? "auto" : decodeMode;
        this.gpuAdapterIndex = gpuAdapterIndex;
        this.eqEnabled = eqEnabled;
        this.eqPresetIndex = eqPresetIndex;
        this.volumeNormalize = volumeNormalize;
        // 每次初始化都按调用方给的值刷新期望设备：null/空 = 系统默认，
        // 这样重建内核（切解码器/显卡/EQ）后不会悄悄把用户选的设备丢掉。
        desiredAudioDevice = string.IsNullOrWhiteSpace(audioDeviceId) ? null : audioDeviceId;

        lock (CoreLock)
        {
            if (!coreInitialized)
            {
                Core.Initialize(libraryPath);
                coreInitialized = true;
            }
        }

        // 已初始化时：解码/音频参数未变则跳过，变了则重建内核后立即生效
        if (mediaPlayer is not null)
        {
            var args = BuildArgs();
            if (args.SequenceEqual(currentArgs))
            {
                ApplyEqualizer();
                return;
            }
            RebuildCore();
            return;
        }

        BuildCore();
    }

    /// <summary>按当前设置重建 LibVLC + MediaPlayer（切换解码器/显卡/音频滤镜后立即生效）。</summary>
    private void RebuildCore()
    {
        DisarmWatchdog();
        DisarmRestore();
        try
        {
            // 先停，再拆内核：libVLC 的 Dispose 会等解码线程退出，边播边拆容易卡住
            mediaPlayer?.Stop();
        }
        catch
        {
            // 已停止或内核异常时忽略
        }

        try
        {
            mediaPlayer?.UnsetEqualizer();
        }
        catch
        {
            // 内核重建路径上的 unset 失败无需处理
        }

        currentEqualizer?.Dispose();
        currentEqualizer = null;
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
        // 回调用局部快照：重建内核时 mediaPlayer 字段会被置空，直接读字段会抛 NRE。
        var player = mediaPlayer;
        player.TimeChanged += (_, e) =>
            TimeChanged?.Invoke(ToSeconds(e.Time), ToSeconds(player.Length));
        player.LengthChanged += (_, e) =>
            TimeChanged?.Invoke(ToSeconds(player.Time), ToSeconds(e.Length));
        mediaPlayer.Playing += (_, _) =>
        {
            // 音频输出设备必须在音频输出创建之后才生效，但**绝不能在 libVLC 的事件线程上同步调用**：
            // libvlc_audio_output_device_set 内部要等音频输出线程，而音频输出线程此刻
            // 正在等这个事件回调返回 → 直接死锁。表现是状态一直是 Playing、
            // 进度永远停在 0、画面黑/白、之后暂停/拖动全部卡住（本机 libvlc 3.0.21 已实测复现）。
            // 只有用户真的选了设备才需要重放一次，且丢到线程池延后执行。
            if (!string.IsNullOrWhiteSpace(desiredAudioDevice))
                QueueAudioDeviceApply(player);
            StateChanged?.Invoke();
        };
        mediaPlayer.Paused += (_, _) => StateChanged?.Invoke();
        mediaPlayer.Stopped += (_, _) => StateChanged?.Invoke();
        mediaPlayer.EndReached += (_, _) =>
        {
            StateChanged?.Invoke();
            EndReached?.Invoke();
        };
        // 解码/输出直接报错时立刻降级，不用等看门狗
        mediaPlayer.EncounteredError += (_, _) => RequestFallback("encountered-error");

        ApplyEqualizer();
        RestorePlayerState();
    }

    /// <summary>
    /// 把期望状态灌回新建的 MediaPlayer：重建内核只保留音量，静音/倍速/字幕延迟等会丢失。
    /// 字幕轨 id 依赖媒体加载后的 SpuDescription，放到 StartMedia 里恢复。
    /// </summary>
    private void RestorePlayerState()
    {
        if (mediaPlayer is null)
            return;
        try
        {
            mediaPlayer.Mute = desiredMute;
            if (desiredRate > 0 && Math.Abs(mediaPlayer.Rate - desiredRate) > 0.001f)
                mediaPlayer.SetRate(desiredRate);
            if (desiredSpuDelay != 0)
                mediaPlayer.SetSpuDelay(desiredSpuDelay);
        }
        catch
        {
            // 新内核尚未就绪时个别属性设置失败可忽略，StartMedia 会再补一次
        }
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

        // 音频滤镜：均衡器与音量标准化都在 filter 链上，未启用时不加，避免影响原始音质
        var filters = new List<string>();
        if (eqEnabled)
            filters.Add("equalizer");
        if (volumeNormalize)
            filters.Add("normvol");
        if (filters.Count > 0)
            args.Add($"--audio-filter={string.Join(',', filters)}");
        if (volumeNormalize)
            args.Add("--norm-max-level=2.0");

        return args.ToArray();
    }

    /// <summary>把当前均衡器预设挂到 MediaPlayer；关闭时解除，恢复原声。</summary>
    private void ApplyEqualizer()
    {
        if (mediaPlayer is null)
            return;

        try
        {
            if (!eqEnabled)
            {
                mediaPlayer.UnsetEqualizer();
                currentEqualizer?.Dispose();
                currentEqualizer = null;
                return;
            }

            var profile = EqProfiles.ByIndex(eqPresetIndex);
            var equalizer = new Equalizer();
            equalizer.SetPreamp(profile.Preamp);
            var bands = Math.Min(profile.Amps.Length, (int)equalizer.BandCount);
            for (var i = 0; i < bands; i++)
                equalizer.SetAmp(profile.Amps[i], (uint)i);

            currentEqualizer?.Dispose();
            currentEqualizer = equalizer;
            mediaPlayer.SetEqualizer(equalizer);
        }
        catch
        {
            // 某些输出模块不支持均衡器，静默降级为原声
        }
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

    public void PlayFile(string path, string slavePath = "") => StartMedia(path, slavePath, resetFallback: true);

    private void StartMedia(string path, string slavePath, bool resetFallback)
    {
        if (!IsInitialized || libVlc is null || mediaPlayer is null ||
            string.IsNullOrWhiteSpace(path))
            return;

        lastUri = path;
        lastSlave = slavePath ?? string.Empty;
        if (resetFallback)
        {
            // 真正换片：清掉上一部的外挂字幕与字幕轨选择，避免串到新片
            fallbackAttempts = 0;
            externalSubtitles.Clear();
            desiredSpu = -1;
            desiredSpuDelay = 0;
        }
        // stateGeneration 用于丢弃重建/换片前派发的在途看门狗回调

        // 不再在 UI 线程同步 Stop + Dispose：libVLC 的 Stop()/Dispose() 会等待解码线程退出，
        // 网络流/大文件切换时可能长时间阻塞 UI；MediaPlayer.Media setter 自身会释放旧 Media，
        // 无需手动 Dispose。直接换 Media 即可，让切换异步完成。
        // 路径可能来自命令行/地址栏/设备列表，new Uri(path) 对非法字符会抛异常；
        // 播放路径上抛异常会被上层当成"未处理异常"直接弹崩溃框，所以先安全解析再动手。
        if (!Uri.TryCreate(path, UriKind.Absolute, out var mediaUri))
        {
            AppLog.Write($"无法解析媒体地址，已忽略：{path}");
            return;
        }

        var media = new Media(libVlc, mediaUri);
        // DASH 站点（B站等）视频/音频分离：把音频流作为从属输入一起加载，否则只有画面没有声音。
        if (!string.IsNullOrWhiteSpace(slavePath))
            media.AddOption($":input-slave={slavePath}");
        mediaPlayer.Media = media;
        mediaPlayer.Play();
        // MediaPlayer 自己持有一份原生引用，这里的包装对象用完就要放掉：
        // 以前每次都 new 不 Dispose，每换一部片就漏一个 Media（原生句柄/解析缓存）。
        media.Dispose();
        // 重建内核后重新挂载外挂字幕并恢复期望状态（AddSlave 随旧内核一起丢失）
        if (externalSubtitles.Count > 0)
        {
            foreach (var sub in externalSubtitles)
            {
                try { mediaPlayer.AddSlave(MediaSlaveType.Subtitle, new Uri(sub).AbsoluteUri, false); }
                catch { /* 单个字幕挂载失败不影响播放 */ }
            }
        }
        if (desiredSpu >= 0)
        {
            try { mediaPlayer.SetSpu(desiredSpu); } catch { /* 轨道尚未就绪 */ }
        }
        // 音频设备不在这里同步下发：起播前下发既可能阻塞，又会被 libvlc 忽略，
        // 统一交给 Playing 事件里的 QueueAudioDeviceApply（延后到音频输出建好之后）。
        ArmWatchdog();
        StateChanged?.Invoke();
    }

    /// <summary>
    /// 延后在线程池上应用音频输出设备，供 Playing 事件使用。
    /// Playing 回调跑在 libVLC 自己的事件线程上，在那条线程里同步调 SetOutputDevice 会死锁
    /// （要等音频输出线程，而对方在等这个回调返回）；换线程 + 稍等一会儿让音频输出真正建好。
    /// </summary>
    private void QueueAudioDeviceApply(MediaPlayer player)
    {
        var expected = player;
        var token = stateGeneration;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(200).ConfigureAwait(false);
                // 期间换片/重建内核/换设备都会改变代次或实例，此时不要再去碰旧播放器
                if (token != stateGeneration || !ReferenceEquals(mediaPlayer, expected))
                    return;
                ApplyAudioDevice(expected);
            }
            catch
            {
                // 设备被拔出/枚举名变化：保持系统默认输出，不影响播放
            }
        });
    }

    /// <summary>
    /// 把指定的音频输出设备应用到播放器。起播前和起播后各调一次：
    /// libVLC 只有在音频输出已经建好时才会真正接受设备切换。
    /// desiredAudioDevice 为空表示"系统默认"，同样要下发一次以撤销之前的指定设备。
    /// 注意：只能在非 libVLC 事件线程上调用。
    /// </summary>
    private void ApplyAudioDevice(MediaPlayer? player)
    {
        if (player is null)
            return;

        try
        {
            // 两个参数都不能想当然（libvlc 3.0.21 本机实测结论）：
            //   module：只有 NULL 才是"立刻切到该设备"，传 "" 或模块名只会存配置、永不生效；
            //   deviceId：传 "" 表示恢复系统默认输出，传 NULL 会被 libvlc 忽略（设备不变）。
            // SetOutputDevice 两个参数都声明为不可空，这里的 null 是有意传的 NULL。
#pragma warning disable CS8625
            player.SetOutputDevice(desiredAudioDevice ?? string.Empty, null);
#pragma warning restore CS8625
        }
        catch
        {
            // 设备已被拔出/枚举名变化：保持系统默认输出，不影响播放
        }
    }

    /// <summary>
    /// 开播后 6 秒检查一次视频输出：只有“存在视频轨却一个都没选中”才判定为硬解/渲染失败。
    /// 纯音频文件 VideoTrackCount 为 0，不会误触发。
    /// </summary>
    private void ArmWatchdog()
    {
        DisarmWatchdog();
        // 代次标记：换片/重建会让旧 timer 的在途回调失效，避免误判新媒体的硬解状态
        var generation = ++stateGeneration;
        var observedPlayer = mediaPlayer;
        videoWatchdog = new System.Threading.Timer(_ =>
        {
            try
            {
                if (generation != stateGeneration || observedPlayer is null)
                    return;
                if (!ReferenceEquals(observedPlayer, mediaPlayer))
                    return;

                var videoFailed = observedPlayer.VideoTrackCount > 0 && observedPlayer.VideoTrack < 0;
                var errored = observedPlayer.State == VLCState.Error;
                if (videoFailed || errored)
                    RequestFallback(videoFailed ? "no-video-track" : "state-error");
            }
            catch
            {
                // 看门狗自身异常不影响播放
            }
        }, null, TimeSpan.FromSeconds(6), Timeout.InfiniteTimeSpan);
    }

    private void DisarmWatchdog()
    {
        // 先递增代次让在途回调失效，再释放 timer
        stateGeneration++;
        videoWatchdog?.Dispose();
        videoWatchdog = null;
    }

    /// <summary>把回退动作切到 UI 线程执行：重建内核会持有窗口/渲染资源，跨线程操作不安全。</summary>
    private void RequestFallback(string reason)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            TryFallback(reason);
        else
            dispatcher.BeginInvoke(() => TryFallback(reason));
    }

    /// <summary>
    /// 硬解失败降级：按 FallbackChain 取下一档，重建内核后回到原播放点继续。
    /// 每个媒体最多降两档（d3d11va→dxva2→none），到软解后不再重试，避免死循环。
    /// </summary>
    private void TryFallback(string reason)
    {
        if (Interlocked.Exchange(ref fallbackBusy, 1) == 1)
            return;

        try
        {
            if (mediaPlayer is null || string.IsNullOrWhiteSpace(lastUri))
                return;
            if (fallbackAttempts >= 2)
                return;

            var current = decodeMode.ToLowerInvariant();
            if (!FallbackChain.TryGetValue(current, out var next) || next == current)
                return;

            fallbackAttempts++;
            var resumeSeconds = ToSeconds(mediaPlayer.Time);
            AppLog.Write($"硬解回退：{reason}，{current} → {next}，回到 {resumeSeconds}s");
            decodeMode = next;
            RebuildCore();
            DecodeFallback?.Invoke(next);
            StartMedia(lastUri, lastSlave, resetFallback: false);
            ScheduleSeek(resumeSeconds);
        }
        catch (Exception ex)
        {
            AppLog.Write($"硬解回退失败（保持当前模式）：{ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref fallbackBusy, 0);
        }
    }

    /// <summary>撤销尚未触发的位置回跳，避免停止/换片后滑块被拉回旧位置。</summary>
    private void DisarmRestore()
    {
        restoreTimer?.Dispose();
        restoreTimer = null;
    }

    /// <summary>重建后跳回原位置：VLC 起播需要一点时间，900ms 后再 Seek。</summary>
    private void ScheduleSeek(long seconds)
    {
        if (seconds <= 2)
            return;

        DisarmRestore();
        // 代次比对：期间若发生停止/换片/再次重建，旧 timer 回调直接作废
        var generation = stateGeneration;
        restoreTimer = new System.Threading.Timer(_ =>
        {
            if (generation != stateGeneration)
                return;
            try
            {
                var player = mediaPlayer;
                if (player is not null)
                {
                    player.Time = seconds * 1000;
                    TimeChanged?.Invoke(seconds, ToSeconds(player.Length));
                }
            }
            catch
            {
                // 位置回跳失败时从头播，不影响功能
            }
        }, null, TimeSpan.FromMilliseconds(900), Timeout.InfiniteTimeSpan);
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
        DisarmWatchdog();
        DisarmRestore();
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
        get => mediaPlayer?.Mute ?? desiredMute;
        set
        {
            desiredMute = value;
            if (mediaPlayer is not null)
                mediaPlayer.Mute = value;
        }
    }

    /// <summary>用 libVLC 解析本地文件，取视频轨宽高与时长（同步，默认最多等 3 秒）。</summary>
    public (bool HasVideo, int Width, int Height, long DurationSeconds) ProbeMedia(string path, int timeoutMs = 3000)
    {
        if (libVlc is null || string.IsNullOrWhiteSpace(path))
            return (false, 0, 0, 0);

        try
        {
            using var media = new Media(libVlc, new Uri(path));
            media.Parse(MediaParseOptions.ParseLocal, Math.Clamp(timeoutMs, 500, 15000));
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
        desiredAudioDevice = deviceId;
        if (mediaPlayer is null)
            return;

        // 用户主动切换设备：同样不在调用线程上同步下发（这条路径可能落在 libVLC 事件回调链上），
        // 也不能阻塞 UI。desiredAudioDevice 为空时要下发 "" 才能撤销之前的指定设备。
        var player = mediaPlayer;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(120).ConfigureAwait(false);
                if (!ReferenceEquals(mediaPlayer, player))
                    return;
                ApplyAudioDevice(player);
            }
            catch
            {
                // 忽略：保持当前输出设备
            }
        });
    }

    public float Rate
    {
        get => mediaPlayer?.Rate ?? desiredRate;
        set
        {
            if (value <= 0)
                return;
            desiredRate = value;
            if (mediaPlayer is not null)
                mediaPlayer.SetRate(value);
        }
    }

    /// <summary>运行中加载外挂字幕（SRT/ASS/VTT 均可，VLC 自行渲染），并立即切到该轨。</summary>
    public bool AddExternalSubtitle(string path)
    {
        if (mediaPlayer is null || string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            var ok = mediaPlayer.AddSlave(MediaSlaveType.Subtitle, new Uri(path).AbsoluteUri, true);
            if (ok && !externalSubtitles.Contains(path, StringComparer.OrdinalIgnoreCase))
                externalSubtitles.Add(path);
            return ok;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>当前可选字幕轨：-1 为关闭，其余为内嵌轨或已加载的外挂轨。</summary>
    public IReadOnlyList<SubtitleTrackOption> GetSubtitleTracks()
    {
        if (mediaPlayer is null)
            return [new SubtitleTrackOption(-1, "关闭")];

        var result = new List<SubtitleTrackOption> { new(-1, "关闭") };
        try
        {
            foreach (var track in mediaPlayer.SpuDescription)
                result.Add(new SubtitleTrackOption(track.Id, track.Name));
        }
        catch
        {
            // 轨道枚举失败时只保留“关闭”
        }
        return result;
    }

    public void SetSubtitleTrack(int id)
    {
        desiredSpu = id;
        if (mediaPlayer is not null)
            mediaPlayer.SetSpu(id);
    }

    /// <summary>当前选中字幕轨（-1 = 关闭）。</summary>
    public int SubtitleTrack => mediaPlayer?.Spu ?? desiredSpu;

    /// <summary>字幕延迟（毫秒，正数表示字幕晚出现）。</summary>
    public long SubtitleDelayMs
    {
        get => mediaPlayer?.SpuDelay ?? desiredSpuDelay;
        set
        {
            desiredSpuDelay = value;
            if (mediaPlayer is not null)
                mediaPlayer.SetSpuDelay(value);
        }
    }

    public void Dispose()
    {
        DisarmWatchdog();
        DisarmRestore();
        currentEqualizer?.Dispose();
        currentEqualizer = null;
        mediaPlayer?.Dispose();
        mediaPlayer = null;
        libVlc?.Dispose();
        libVlc = null;
    }
}
