using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlyFire.DlanPlayer.Models;
using FlyFire.DlanPlayer.Services;

namespace FlyFire.DlanPlayer.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IDlanDiscoveryService discoveryService;
    private readonly IShareBrowseService shareService;
    private readonly ILibVlcRuntimeService runtimeService;
    private readonly IPlaybackService playbackService;
    private readonly IFileDialogService fileDialogService;
    private readonly ICastService castService;
    private readonly ICacheService cacheService;
    private readonly ISubtitleService subtitleService;
    private readonly ISettingsService settingsService;
    private readonly IGpuService gpuService;
    private readonly ILocalMediaShareService localMediaShare;
    private readonly Stack<string> browseHistory = new();
    private readonly Stack<string> browsePathHistory = new();

    // 投屏状态：起点对齐 + 低频偏差纠偏（读接收端真实进度，偏差大才补一次 Seek）
    private CancellationTokenSource? castFollowCts;
    private DlanDevice? castingDevice;
    private string? castingSharedUrl;
    private bool previousMuteBeforeCast;
    private int castFailureCount;
    private DateTime lastCastCorrectAt = DateTime.MinValue;
    private int castPositionReadFailures;

    private AppScene previousScene = AppScene.Welcome;
    private string currentObjectId = "0";
    private string downloadSourceLabel = string.Empty;

    public MainViewModel(
        IDlanDiscoveryService discoveryService,
        IShareBrowseService shareService,
        ILibVlcRuntimeService runtimeService,
        IPlaybackService playbackService,
        IFileDialogService fileDialogService,
        ICastService castService,
        ICacheService cacheService,
        ISubtitleService subtitleService,
        ISettingsService settingsService,
        IGpuService gpuService,
        ILocalMediaShareService localMediaShare)
    {
        this.discoveryService = discoveryService;
        this.shareService = shareService;
        this.runtimeService = runtimeService;
        this.playbackService = playbackService;
        this.fileDialogService = fileDialogService;
        this.castService = castService;
        this.cacheService = cacheService;
        this.subtitleService = subtitleService;
        this.settingsService = settingsService;
        this.gpuService = gpuService;
        this.localMediaShare = localMediaShare;

        GpuAdapters = gpuService.GetAdapters();
        selectedDecodeMode = NormalizeDecodeMode(settingsService.DecodeMode);
        selectedGpuIndex = settingsService.GpuAdapterIndex;
        // 若保存的索引越界，回退到自动
        if (selectedGpuIndex < -1 || selectedGpuIndex >= GpuAdapters.Count)
            selectedGpuIndex = -1;
        selectedGpuComboIndex = selectedGpuIndex + 1;

        subtitleService.SubtitleChanged += text =>
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
                SubtitleText = text;
            else
                dispatcher.BeginInvoke(() => SubtitleText = text);
        };

        playbackService.StateChanged += () =>
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
                IsPlaying = playbackService.IsPlaying;
            else
                dispatcher.BeginInvoke(() => IsPlaying = playbackService.IsPlaying);
        };
        playbackService.TimeChanged += (time, length) =>
        {
            void Apply()
            {
                // 拖动进度条期间不回写当前时间，避免滑块跳动与 Seek 重入
                if (!IsSeeking)
                    TimeSeconds = time;
                LengthSeconds = length;
            }

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
                Apply();
            else
                dispatcher.BeginInvoke(Apply);
        };

        InitializeCommand = new AsyncRelayCommand(InitializeAsync);
        RefreshDevicesCommand = new AsyncRelayCommand(RefreshDevicesAsync, () => !IsBusy);
        SelectDeviceCommand = new AsyncRelayCommand<DlanDevice>(SelectDeviceAsync);
        PlayMediaCommand = new AsyncRelayCommand<MediaItem>(PlayMediaAsync);
        OpenLocalFileCommand = new AsyncRelayCommand(OpenLocalFileAsync);
        GoBackCommand = new AsyncRelayCommand(GoBackAsync, () => browseHistory.Count > 0);
        PlayPauseCommand = new RelayCommand(() =>
        {
            playbackService.PlayPause();
            // 指令同步：投屏中本地播放/暂停时推一次对应指令，之后由接收端自行播放
            var device = castingDevice;
            if (IsCasting && device is not null)
            {
                var nowPlaying = playbackService.IsPlaying;
                _ = PushCastActionAsync(
                    () => nowPlaying ? castService.PlayAsync(device) : castService.PauseAsync(device),
                    nowPlaying ? "继续" : "暂停");
            }
        });
        StopCommand = new RelayCommand(() =>
        {
            if (IsCasting)
                StopCast();
            playbackService.Stop();
            if (IsSubtitleOn)
            {
                subtitleService.Stop();
                IsSubtitleOn = false;
                SubtitleText = string.Empty;
            }
            TimeSeconds = 0;
            LengthSeconds = 0;
            PlaybackRate = 1f;
            SetScene(AppScene.Browse);
            StatusText = "播放已停止，缓存已释放";
        });
        PreviousCommand = new RelayCommand(Previous);
        NextCommand = new RelayCommand(Next);
        SeekCommand = new RelayCommand<double>(Seek);
        VolumeCommand = new RelayCommand<double>(value => playbackService.Volume = (int)value);
        ToggleFullscreenCommand = new RelayCommand(ToggleFullscreen);
        RetryDownloadCommand = new AsyncRelayCommand(InitializeAsync);
        OpenSettingsCommand = new RelayCommand(OpenSettings);
        OpenAboutCommand = new RelayCommand(() => AboutRequested?.Invoke());
        SetRateCommand = new RelayCommand<float>(SetRate);
        ToggleSubtitleCommand = new AsyncRelayCommand(ToggleSubtitleAsync, () => !IsBusy);
        RemoveFromQueueCommand = new RelayCommand<MediaItem>(RemoveFromQueue);
        ClearQueueCommand = new RelayCommand(ClearQueue);
        ToggleQueueCommand = new RelayCommand(() => IsQueuePanelOpen = !IsQueuePanelOpen);
        CastToDeviceCommand = new AsyncRelayCommand<DlanDevice>(CastToDeviceAsync);
        StopCastCommand = new RelayCommand(() => StopCast());
        ToggleLocalMuteCommand = new RelayCommand(ToggleLocalMute);
        ClearCacheCommand = new RelayCommand(ClearCache);
        RefreshCacheSizeCommand = new RelayCommand(RefreshCacheSize);
        ApplyDecodeSettingsCommand = new RelayCommand(ApplyDecodeSettings);

        SetScene(AppScene.Download);
    }

    public ObservableCollection<DlanDevice> Devices { get; } = [];
    public ObservableCollection<MediaItem> MediaItems { get; } = [];

    [ObservableProperty] private DlanDevice? selectedDevice;
    [ObservableProperty] private MediaItem? selectedMedia;
    [ObservableProperty] private AppScene scene;
    [ObservableProperty] private bool isDownloadScene;
    [ObservableProperty] private bool isWelcomeScene;
    [ObservableProperty] private bool isBrowseScene;
    [ObservableProperty] private bool isPlayingScene;
    [ObservableProperty] private bool isFullscreenScene;
    [ObservableProperty] private bool isVideoVisible;
    [ObservableProperty] private bool isFullscreen;
    [ObservableProperty] private bool isRuntimeReady;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshDevicesCommand))]
    private bool isBusy;
    [ObservableProperty] private int downloadProgress;
    [ObservableProperty] private string downloadText = "等待下载";
    [ObservableProperty] private string errorText = string.Empty;
    [ObservableProperty] private string titleContext = "· 首次使用";
    [ObservableProperty] private string statusText = "正在准备播放组件";
    [ObservableProperty] private string deviceStatusText = "尚未发现共享设备";
    [ObservableProperty] private string sharePathText = string.Empty;
    [ObservableProperty] private string emptyHintText = "选择左侧设备后显示共享内容";
    [ObservableProperty] private bool isShareEmpty = true;
    [ObservableProperty] private string playingName = string.Empty;
    [ObservableProperty] private string playingMeta = string.Empty;
    [ObservableProperty] private string runtimePath = string.Empty;
    [ObservableProperty] private bool isPlaying;
    [ObservableProperty] private bool isPlaybackUnavailable;
    [ObservableProperty] private long timeSeconds;
    [ObservableProperty] private long lengthSeconds;
    [ObservableProperty] private bool isSeeking;
    [ObservableProperty] private int volume = 70;
    [ObservableProperty] private float playbackRate = 1f;
    [ObservableProperty] private string subtitleText = string.Empty;
    [ObservableProperty] private bool isSubtitleOn;
    [ObservableProperty] private string subtitleStatus = "未启用";
    [ObservableProperty] private string cacheSizeText = "0 MB";
    [ObservableProperty] private bool isQueuePanelOpen;
    [ObservableProperty] private string castStatusText = string.Empty;
    [ObservableProperty] private bool isCasting;
    [ObservableProperty] private bool isLocalMuted;

    // 解码设置
    public IReadOnlyList<string> DecodeModes { get; } = ["auto", "d3d11va", "dxva2", "none"];
    public IReadOnlyList<GpuOption> GpuAdapters { get; }
    [ObservableProperty] private string selectedDecodeMode = "auto";
    [ObservableProperty] private int selectedGpuIndex = -1;
    // 显卡下拉框的 UI 索引：0=自动，1..N 对应 DXGI 适配器索引 0..N-1
    [ObservableProperty] private int selectedGpuComboIndex;
    [ObservableProperty] private string decodeInfoText = "解码：自动";

    partial void OnSelectedGpuComboIndexChanged(int value) => SelectedGpuIndex = value - 1;
    partial void OnIsLocalMutedChanged(bool value) => OnPropertyChanged(nameof(LocalSoundButtonText));
    partial void OnIsCastingChanged(bool value) => OnPropertyChanged(nameof(CastButtonText));

    public string VersionText => AppVersion.Display;
    public IPlaybackService PlaybackService => playbackService;

    // 时间绑定为字符串：long 秒数无法直接用 StringFormat=mm\:ss（对数字无效，会输出字面文字）
    public string TimeText => FormatTime(TimeSeconds);
    public string LengthText => FormatTime(LengthSeconds);

    // 无内容时给一个非零最小值，避免 Slider.Maximum=0 时滑块跑到右端；有内容时用真实时长
    public double SeekMaximum => LengthSeconds > 0 ? LengthSeconds : 1;

    /// <summary>投屏时本地静音开关文案：当前静音则点一下恢复声音。</summary>
    public string LocalSoundButtonText => IsLocalMuted ? "本地声音" : "本地静音";

    /// <summary>投屏按钮文字：投屏中显示「停止投屏」，否则「投屏」。</summary>
    public string CastButtonText => IsCasting ? "停止投屏" : "投屏";

    private static string FormatTime(long seconds)
    {
        if (seconds < 0)
            seconds = 0;
        return $"{seconds / 60:00}:{seconds % 60:00}";
    }

    private void Seek(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return;

        var max = Math.Max(0, LengthSeconds);
        var seconds = (long)Math.Clamp(Math.Round(value), 0, max);
        playbackService.Time = seconds;
        TimeSeconds = seconds;

        // 指令同步：投屏中用户拖动进度条时推一次 Seek；不做周期性纠偏，避免接收端反复缓冲卡顿
        var device = castingDevice;
        if (IsCasting && device is not null)
            _ = PushCastActionAsync(() => castService.SeekAsync(device, seconds), "跳转");
    }

    partial void OnTimeSecondsChanged(long value) => OnPropertyChanged(nameof(TimeText));
    partial void OnLengthSecondsChanged(long value)
    {
        OnPropertyChanged(nameof(LengthText));
        OnPropertyChanged(nameof(SeekMaximum));
    }

    public IAsyncRelayCommand InitializeCommand { get; }
    public IAsyncRelayCommand RefreshDevicesCommand { get; }
    public IAsyncRelayCommand<DlanDevice> SelectDeviceCommand { get; }
    public IAsyncRelayCommand<MediaItem> PlayMediaCommand { get; }
    public IAsyncRelayCommand OpenLocalFileCommand { get; }
    public IAsyncRelayCommand GoBackCommand { get; }
    public IRelayCommand PlayPauseCommand { get; }
    public IRelayCommand StopCommand { get; }
    public IRelayCommand PreviousCommand { get; }
    public IRelayCommand NextCommand { get; }
    public IRelayCommand<double> SeekCommand { get; }
    public IRelayCommand<double> VolumeCommand { get; }
    public IRelayCommand ToggleFullscreenCommand { get; }
    public IAsyncRelayCommand RetryDownloadCommand { get; }
    public IRelayCommand OpenSettingsCommand { get; }
    public IRelayCommand OpenAboutCommand { get; }
    public IRelayCommand<float> SetRateCommand { get; }
    public IAsyncRelayCommand ToggleSubtitleCommand { get; }
    public IRelayCommand<MediaItem> RemoveFromQueueCommand { get; }
    public IRelayCommand ClearQueueCommand { get; }
    public IRelayCommand ToggleQueueCommand { get; }
    public IAsyncRelayCommand<DlanDevice> CastToDeviceCommand { get; }
    public IRelayCommand StopCastCommand { get; }
    public IRelayCommand ToggleLocalMuteCommand { get; }
    public IRelayCommand ClearCacheCommand { get; }
    public IRelayCommand RefreshCacheSizeCommand { get; }
    public IRelayCommand ApplyDecodeSettingsCommand { get; }

    public event Action? SettingsRequested;
    public event Action? AboutRequested;
    public event Action? PlaybackReady;

    private async Task InitializeAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        ErrorText = string.Empty;
        SetScene(AppScene.Download);
        StatusText = "正在准备播放组件";
        DownloadText = "正在检查 libVLC 运行时…";

        var statusProgress = new Progress<string>(message =>
        {
            DownloadText = message;
            if (message.StartsWith("正在从 ", StringComparison.Ordinal))
            {
                var label = message["正在从 ".Length..]
                    .Replace(" 下载 libVLC 运行时…", string.Empty, StringComparison.Ordinal);
                downloadSourceLabel = $" · {label}";
            }
        });

        var progress = new Progress<int>(value =>
        {
            DownloadProgress = value;
            DownloadText = value >= 100 ? "校验并解压中…" : $"已下载 {value}%{downloadSourceLabel}";
        });

        var status = await runtimeService.EnsureRuntimeAsync(progress, statusProgress);
        if (!status.IsReady)
        {
            ErrorText = string.IsNullOrWhiteSpace(status.Error)
                ? "播放组件未就绪，请检查网络后重试。"
                : status.Error;
            DownloadText = "下载失败";
            StatusText = "播放组件未就绪";
            IsBusy = false;
            return;
        }

        RuntimePath = status.LibraryPath;
        IsRuntimeReady = true;
        var libraryDirectory = Path.GetDirectoryName(status.LibraryPath);
        playbackService.Initialize(
            string.IsNullOrWhiteSpace(libraryDirectory) ? status.Directory : libraryDirectory,
            SelectedDecodeMode, SelectedGpuIndex);
        PlaybackReady?.Invoke();
        Volume = playbackService.Volume;
        RefreshDecodeInfo();

        SetScene(AppScene.Welcome);
        RefreshCacheSize();
        await DiscoverInternalAsync();
        IsBusy = false;
    }

    private async Task RefreshDevicesAsync()
    {
        if (IsBusy)
            return;

        await DiscoverInternalAsync();
    }

    private async Task DiscoverInternalAsync()
    {
        IsBusy = true;
        DeviceStatusText = "正在发现局域网共享设备…";
        StatusText = "正在发现局域网共享设备";

        try
        {
            var devices = await discoveryService.DiscoverAsync();
            Devices.Clear();
            foreach (var device in devices)
                Devices.Add(device);

            var browsableCount = Devices.Count(d => d.CanBrowseShares);
            DeviceStatusText = Devices.Count == 0
                ? "未发现设备，请检查网络或设备共享服务"
                : browsableCount == 0
                    ? $"发现 {Devices.Count} 台设备，均未提供共享服务（灰色不可选）"
                    : $"发现 {Devices.Count} 台设备（{browsableCount} 台可浏览共享）";
            StatusText = DeviceStatusText;

            if (SelectedDevice is not null)
            {
                var refreshed = Devices.FirstOrDefault(d =>
                    string.Equals(d.Usn, SelectedDevice.Usn, StringComparison.OrdinalIgnoreCase));
                if (refreshed is null)
                {
                    SelectedDevice = null;
                    MediaItems.Clear();
                    SetScene(AppScene.Welcome);
                }
                else if (!refreshed.CanBrowseShares)
                {
                    // 刷新后设备不再提供共享服务：取消选中，避免继续浏览已失效的内容
                    SelectedDevice = null;
                    MediaItems.Clear();
                    IsShareEmpty = true;
                    EmptyHintText = "该设备未提供共享服务，无法浏览内容";
                    SetScene(AppScene.Welcome);
                }
                else
                {
                    SelectedDevice = refreshed;
                }
            }
        }
        catch (Exception ex)
        {
            DeviceStatusText = $"设备发现失败：{ex.Message}";
            StatusText = DeviceStatusText;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task SelectDeviceAsync(DlanDevice? device)
    {
        if (device is null || !device.IsOnline)
            return;

        // 没有 ContentDirectory 共享服务的设备（含纯投屏设备）在列表中置灰且不可选；
        // 投屏能力仍通过底部「投屏」菜单使用，不影响共享浏览流程。
        if (!device.CanBrowseShares)
        {
            StatusText = device.CanCast
                ? $"{device.Name} 是投屏接收端，无共享服务；可通过底部「投屏」推送媒体"
                : $"{device.Name} 未提供可用服务，无法选择";
            return;
        }

        foreach (var item in Devices)
            item.IsSelected = item == device;

        SelectedDevice = device;
        currentObjectId = "0";
        browseHistory.Clear();
        browsePathHistory.Clear();
        GoBackCommand.NotifyCanExecuteChanged();

        await LoadSharesAsync(device, "0", device.Name);
    }

    private async Task LoadSharesAsync(DlanDevice device, string objectId, string pathText)
    {
        StatusText = "正在读取共享内容";
        try
        {
            var shares = await shareService.GetSharesAsync(device, objectId);
            MediaItems.Clear();
            foreach (var item in shares)
                MediaItems.Add(item);

            currentObjectId = objectId;
            SharePathText = pathText;
            IsShareEmpty = MediaItems.Count == 0;
            EmptyHintText = IsShareEmpty ? "该目录没有可浏览的共享内容" : string.Empty;
            SetScene(AppScene.Browse);
            StatusText = IsShareEmpty ? EmptyHintText : $"{pathText} · 共 {MediaItems.Count} 项";
        }
        catch (Exception ex)
        {
            MediaItems.Clear();
            IsShareEmpty = true;
            EmptyHintText = $"读取共享内容失败：{ex.Message}";
            SharePathText = pathText;
            SetScene(AppScene.Browse);
            StatusText = EmptyHintText;
        }
    }

    private async Task GoBackAsync()
    {
        if (SelectedDevice is null || browseHistory.Count == 0)
            return;

        var parentId = browseHistory.Pop();
        var parentPath = browsePathHistory.Pop();
        await LoadSharesAsync(SelectedDevice, parentId, parentPath);
        GoBackCommand.NotifyCanExecuteChanged();
    }

    private async Task PlayMediaAsync(MediaItem? item)
    {
        if (item is null)
            return;

        if (item.IsContainer)
        {
            if (SelectedDevice is null)
                return;
            browseHistory.Push(currentObjectId);
            browsePathHistory.Push(SharePathText);
            await LoadSharesAsync(SelectedDevice, item.ObjectId, item.Name);
            GoBackCommand.NotifyCanExecuteChanged();
            return;
        }

        if (!item.IsPlayable)
        {
            StatusText = "该媒体没有可直接播放的网络地址";
            IsPlaybackUnavailable = true;
            return;
        }

        foreach (var media in MediaItems)
            media.IsPlaying = media == item;

        SelectedMedia = item;
        PlayingName = item.Name;
        PlayingMeta = $"{item.Source} · {item.Meta}";
        IsPlaybackUnavailable = false;
        SubtitleText = string.Empty;
        if (IsCasting)
            StopCast();
        playbackService.Play(item);
        playbackService.Rate = PlaybackRate;
        SetScene(AppScene.Playing);
        StatusText = $"正在播放：{item.Name}";
    }

    private async Task OpenLocalFileAsync()
    {
        var path = fileDialogService.OpenMediaFile();
        if (string.IsNullOrWhiteSpace(path))
            return;

        await PlayMediaAsync(new MediaItem
        {
            Name = Path.GetFileName(path),
            Meta = "本地文件",
            Source = "本地",
            Uri = path
        });
    }

    private void Previous() => PlayAdjacent(-1);

    private void Next() => PlayAdjacent(1);

    private void PlayAdjacent(int direction)
    {
        var playable = MediaItems.Where(item => item.IsPlayable).ToList();
        if (playable.Count == 0)
            return;

        var index = SelectedMedia is null ? 0 : playable.IndexOf(SelectedMedia);
        if (index < 0)
            index = 0;
        PlayMediaCommand.Execute(playable[(index + direction + playable.Count) % playable.Count]);
    }

    private void ToggleFullscreen()
    {
        if (Scene == AppScene.Fullscreen)
        {
            SetScene(previousScene);
            return;
        }

        // 仅在真正播放时才允许全屏；Browse/Welcome 下进入全屏会得到空 VideoView（白屏）
        if (Scene == AppScene.Playing && SelectedMedia is not null && SelectedMedia.IsPlayable)
        {
            previousScene = Scene;
            SetScene(AppScene.Fullscreen);
        }
    }

    private void OpenSettings() => SettingsRequested?.Invoke();

    /// <summary>保存并立即重建播放内核，让解码模式/显卡选择马上生效。</summary>
    private void ApplyDecodeSettings()
    {
        var mode = NormalizeDecodeMode(SelectedDecodeMode);
        SelectedDecodeMode = mode;
        settingsService.DecodeMode = mode;
        settingsService.GpuAdapterIndex = SelectedGpuIndex;
        settingsService.Save();

        if (!IsRuntimeReady)
        {
            StatusText = "解码设置已保存，播放组件就绪后生效";
            RefreshDecodeInfo();
            return;
        }

        // 停止当前播放并重建内核后立即恢复播放状态（VideoView 通过 PlaybackReady 重新挂载）
        var wasPlaying = SelectedMedia is not null && IsPlaying;
        var resumeMedia = SelectedMedia;
        playbackService.Stop();
        playbackService.Initialize(RuntimePath, mode, SelectedGpuIndex);
        PlaybackReady?.Invoke();
        RefreshDecodeInfo();

        if (wasPlaying && resumeMedia is not null)
        {
            playbackService.Play(resumeMedia);
            StatusText = $"解码器已切换并继续播放：{DecodeInfoText}";
        }
        else
        {
            StatusText = $"解码设置已生效：{DecodeInfoText}";
        }
    }

    private void RefreshDecodeInfo()
    {
        var modeLabel = SelectedDecodeMode switch
        {
            "d3d11va" => "D3D11VA 硬解",
            "dxva2" => "DXVA2 硬解",
            "none" => "软件解码",
            _ => "自动"
        };
        var gpuLabel = SelectedGpuIndex >= 0 && SelectedGpuIndex < GpuAdapters.Count
            ? GpuAdapters[SelectedGpuIndex].Name
            : "自动";
        DecodeInfoText = $"解码：{modeLabel} · 显卡：{gpuLabel}";
    }

    private static string NormalizeDecodeMode(string? mode) =>
        mode?.ToLowerInvariant() is "d3d11va" or "dxva2" or "none" ? mode.ToLowerInvariant() : "auto";

    private void SetRate(float rate)
    {
        playbackService.Rate = rate;
        PlaybackRate = rate;
        StatusText = $"播放速度：{rate:0.##}×";
    }

    private async Task ToggleSubtitleAsync()
    {
        if (IsSubtitleOn)
        {
            subtitleService.Stop();
            IsSubtitleOn = false;
            SubtitleStatus = "已关闭";
            StatusText = "AI 字幕已关闭";
            return;
        }

        IsBusy = true;
        try
        {
            if (!subtitleService.IsModelReady)
            {
                SubtitleStatus = "正在准备字幕模型…";
                var ok = await subtitleService.EnsureModelAsync(
                    new Progress<int>(),
                    new Progress<string>(msg => { SubtitleStatus = msg; StatusText = msg; }));
                if (!ok)
                {
                    SubtitleStatus = "字幕模型未就绪";
                    StatusText = SubtitleStatus;
                    return;
                }
            }

            var started = await subtitleService.StartAsync(
                new Progress<string>(msg => { SubtitleStatus = msg; StatusText = msg; }));
            IsSubtitleOn = started;
            SubtitleStatus = started ? subtitleService.ModelStatus : "启动失败";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RemoveFromQueue(MediaItem? item)
    {
        if (item is null || item.IsPlaying)
            return;
        MediaItems.Remove(item);
        IsShareEmpty = MediaItems.Count == 0;
        StatusText = $"已从队列移除：{item.Name}";
    }

    private void ClearQueue()
    {
        foreach (var item in MediaItems.Where(i => !i.IsPlaying).ToList())
            MediaItems.Remove(item);
        IsShareEmpty = MediaItems.Count == 0;
        StatusText = "队列已清空";
    }

    /// <summary>点投屏按钮时快速发现可投屏设备：短窗口 SSDP，合并进设备列表后返回可投屏集合。</summary>
    public async Task<IReadOnlyList<DlanDevice>> DiscoverCastDevicesAsync()
    {
        try
        {
            var found = await discoveryService.DiscoverAsync(TimeSpan.FromSeconds(3));
            foreach (var device in found)
            {
                var existing = Devices.FirstOrDefault(d =>
                    string.Equals(d.Usn, device.Usn, StringComparison.OrdinalIgnoreCase));
                if (existing is null)
                    Devices.Add(device);
                else if (!existing.CanCast && device.CanCast)
                {
                    // 原设备未识别出投屏服务，用新发现的结果替换
                    var index = Devices.IndexOf(existing);
                    Devices[index] = device;
                }
            }
            return Devices.Where(d => d.CanCast).ToList();
        }
        catch
        {
            return Devices.Where(d => d.CanCast).ToList();
        }
    }

    private async Task CastToDeviceAsync(DlanDevice? device)
    {
        if (device is null || !device.CanCast)
        {
            CastStatusText = "该设备不支持投屏";
            StatusText = CastStatusText;
            return;
        }
        if (SelectedMedia is null || !SelectedMedia.IsPlayable)
        {
            CastStatusText = "请先选择要投屏的媒体";
            StatusText = CastStatusText;
            return;
        }

        if (IsCasting)
            StopCast();

        StatusText = $"正在投屏到 {device.Name}…";
        CastStatusText = StatusText;
        string? sharedUrl = null;
        try
        {
            // 起点对齐本地当前进度；之后由用户操作（播放/暂停/拖动）指令同步，不做周期性纠偏
            var startSeconds = Math.Max(0, playbackService.Time);
            var mediaToCast = SelectedMedia;
            if (IsLocalFile(SelectedMedia))
            {
                sharedUrl = localMediaShare.ShareFile(SelectedMedia.Uri, device.IpAddress);
                if (string.IsNullOrWhiteSpace(sharedUrl))
                    throw new InvalidOperationException("无法分享本地文件（文件路径无效或无可用局域网地址）");

                // libVLC 解析可能等待数秒，放后台线程避免冻结 UI
                var probe = await Task.Run(() => playbackService.ProbeMedia(SelectedMedia.Uri));
                long size = 0;
                try { size = new FileInfo(SelectedMedia.Uri).Length; } catch { }
                mediaToCast = new MediaItem
                {
                    Name = SelectedMedia.Name,
                    Uri = sharedUrl,
                    ObjectId = SelectedMedia.ObjectId,
                    ParentId = SelectedMedia.ParentId,
                    Source = "本地分享",
                    Meta = SelectedMedia.Meta,
                    Width = probe.Width,
                    Height = probe.Height,
                    DurationSeconds = probe.DurationSeconds,
                    SizeBytes = size
                };
            }

            await castService.CastAsync(device, mediaToCast, startSeconds);

            castingDevice = device;
            castingSharedUrl = sharedUrl;
            previousMuteBeforeCast = playbackService.IsMuted;
            playbackService.IsMuted = true;
            IsLocalMuted = true;
            IsCasting = true;
            castFailureCount = 0;
            castPositionReadFailures = 0;
            lastCastCorrectAt = DateTime.UtcNow;
            StartCastFollow();

            CastStatusText = $"已投屏到 {device.Name}（投屏中，本地已静音；播放/暂停/拖动会同步）" +
                (sharedUrl is null ? string.Empty : " · 本地文件已分享");
            StatusText = CastStatusText;
        }
        catch (Exception ex)
        {
            if (sharedUrl is not null)
                localMediaShare.Release(sharedUrl);
            castingDevice = null;
            castingSharedUrl = null;
            IsCasting = false;
            CastStatusText = $"投屏失败：{ex.Message}";
            StatusText = CastStatusText;
        }
    }

    private static bool IsLocalFile(MediaItem item)
    {
        var uri = item.Uri;
        if (string.IsNullOrWhiteSpace(uri))
            return false;
        if (uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            uri.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase))
            return false;
        // 本地绝对路径或未带协议的网络地址均视为本地文件
        return !uri.Contains("://", StringComparison.Ordinal);
    }

    private static void RunOnUi(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            action();
        else
            dispatcher.BeginInvoke(action);
    }

    private void StartCastFollow()
    {
        castFollowCts?.Cancel();
        castFollowCts = new CancellationTokenSource();
        _ = Task.Run(() => CastFollowLoopAsync(castFollowCts.Token));
    }

    // 纠偏参数：每 2 秒读一次接收端进度；偏差 > 4 秒才补一次 Seek；两次纠偏至少间隔 8 秒
    private const int CastCheckIntervalMs = 2000;
    private const int CastDriftThresholdSeconds = 4;
    private static readonly TimeSpan CastCorrectCooldown = TimeSpan.FromSeconds(8);

    /// <summary>
    /// 方案 B 低频纠偏：本地保持播放（静音）作为时钟源，周期性读取接收端真实进度 REL_TIME，
    /// 只有偏差超过阈值且过了冷却期才补一次 Seek。小偏差不动，避免 0.0.15 那种每 2 秒强制定位导致的缓冲卡顿。
    /// 播放/暂停与用户拖动仍即时推送（见 PlayPauseCommand / Seek）。
    /// </summary>
    private async Task CastFollowLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(CastCheckIntervalMs, token);
                var device = castingDevice;
                if (device is null || !IsCasting)
                    break;
                // 本地媒体被清空：结束投屏并恢复本地声音
                if (playbackService.MediaPlayer?.Media is null)
                {
                    RunOnUi(() => StopCast("本地播放已停止，投屏结束"));
                    break;
                }

                // 本地暂停时不纠偏（暂停指令已即时推送，接收端停在同一点）
                if (!playbackService.IsPlaying)
                    continue;

                var localSeconds = Math.Max(0, playbackService.Time);
                var remote = await castService.GetPositionSecondsAsync(device, token);
                if (remote is null)
                {
                    // 设备不支持 GetPositionInfo：计数后降级为「不纠偏」，仅起点对齐 + 指令同步
                    castPositionReadFailures++;
                    if (castPositionReadFailures == 3)
                        RunOnUi(() => { CastStatusText = "接收端不支持进度读取，仅同步播放/暂停与拖动"; });
                    continue;
                }
                castPositionReadFailures = 0;

                var drift = localSeconds - remote.Value;
                if (Math.Abs(drift) > CastDriftThresholdSeconds &&
                    DateTime.UtcNow - lastCastCorrectAt >= CastCorrectCooldown)
                {
                    await castService.SeekAsync(device, localSeconds, token);
                    lastCastCorrectAt = DateTime.UtcNow;
                    RunOnUi(() => { CastStatusText = $"已校正投屏进度（偏差 {Math.Abs(drift)} 秒）"; });
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                castFailureCount++;
                if (castFailureCount >= 3)
                {
                    RunOnUi(() => StopCast($"投屏纠偏失败：{ex.Message}"));
                    break;
                }
            }
        }
    }

    /// <summary>推送单次投屏指令（播放/暂停/跳转），连续失败 3 次自动停止投屏。</summary>
    private async Task PushCastActionAsync(Func<Task> action, string actionName)
    {
        try
        {
            await action();
            castFailureCount = 0;
        }
        catch (Exception ex)
        {
            castFailureCount++;
            if (castFailureCount >= 3)
            {
                RunOnUi(() => StopCast($"投屏{actionName}连续失败：{ex.Message}"));
                castFailureCount = 0;
            }
            else
            {
                RunOnUi(() => { CastStatusText = $"投屏{actionName}失败，可重试（{castFailureCount}/3）"; });
            }
        }
    }

    private void StopCast(string? message = null)
    {
        castFollowCts?.Cancel();
        castFollowCts = null;
        var device = castingDevice;
        castingDevice = null;
        var sharedUrl = castingSharedUrl;
        castingSharedUrl = null;

        if (device is not null)
            _ = Task.Run(async () => { try { await castService.StopAsync(device); } catch { } });
        if (sharedUrl is not null)
            localMediaShare.Release(sharedUrl);

        playbackService.IsMuted = previousMuteBeforeCast;
        IsLocalMuted = previousMuteBeforeCast;
        IsCasting = false;
        CastStatusText = message ?? "已停止投屏";
        StatusText = CastStatusText;
    }

    private void ToggleLocalMute()
    {
        playbackService.IsMuted = !playbackService.IsMuted;
        IsLocalMuted = playbackService.IsMuted;
        CastStatusText = IsLocalMuted ? "本地已静音，投屏继续" : "本地声音已打开，投屏继续";
        StatusText = CastStatusText;
    }

    private void ClearCache()
    {
        var freed = cacheService.ClearCache();
        RefreshCacheSize();
        StatusText = $"已清理缓存 {freed / 1024 / 1024} MB";
    }

    private void RefreshCacheSize()
    {
        var bytes = cacheService.GetCacheSizeBytes();
        CacheSizeText = bytes >= 1024 * 1024
            ? $"{bytes / 1024 / 1024} MB"
            : $"{bytes / 1024} KB";
    }

    private void SetScene(AppScene value)
    {
        Scene = value;
        IsDownloadScene = value == AppScene.Download;
        IsWelcomeScene = value == AppScene.Welcome;
        IsBrowseScene = value == AppScene.Browse;
        IsPlayingScene = value == AppScene.Playing;
        IsFullscreenScene = value == AppScene.Fullscreen;
        // 播放与全屏共用同一个 VideoView，切换场景时不能隐藏视频画面
        IsVideoVisible = value is AppScene.Playing or AppScene.Fullscreen;
        IsFullscreen = value == AppScene.Fullscreen;

        TitleContext = value switch
        {
            AppScene.Download => "· 首次使用",
            AppScene.Welcome => "· 欢迎使用",
            AppScene.Fullscreen => string.IsNullOrWhiteSpace(PlayingName) ? "· 全屏" : $"· {PlayingName}",
            AppScene.Browse => string.IsNullOrWhiteSpace(SharePathText) ? "· 共享" : $"· {SharePathText}",
            _ => string.IsNullOrWhiteSpace(PlayingName) ? "· 播放中" : $"· {PlayingName}"
        };
    }
}
