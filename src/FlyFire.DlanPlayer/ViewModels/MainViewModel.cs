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
    private readonly Stack<string> browseHistory = new();
    private readonly Stack<string> browsePathHistory = new();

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
        ISubtitleService subtitleService)
    {
        this.discoveryService = discoveryService;
        this.shareService = shareService;
        this.runtimeService = runtimeService;
        this.playbackService = playbackService;
        this.fileDialogService = fileDialogService;
        this.castService = castService;
        this.cacheService = cacheService;
        this.subtitleService = subtitleService;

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
        PlayPauseCommand = new RelayCommand(() => playbackService.PlayPause());
        StopCommand = new RelayCommand(() =>
        {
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
        ClearCacheCommand = new RelayCommand(ClearCache);
        RefreshCacheSizeCommand = new RelayCommand(RefreshCacheSize);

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

    public string VersionText => AppVersion.Display;
    public IPlaybackService PlaybackService => playbackService;

    // 时间绑定为字符串：long 秒数无法直接用 StringFormat=mm\:ss（对数字无效，会输出字面文字）
    public string TimeText => FormatTime(TimeSeconds);
    public string LengthText => FormatTime(LengthSeconds);

    // 无内容时给一个非零最小值，避免 Slider.Maximum=0 时滑块跑到右端；有内容时用真实时长
    public double SeekMaximum => LengthSeconds > 0 ? LengthSeconds : 1;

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
    public IRelayCommand ClearCacheCommand { get; }
    public IRelayCommand RefreshCacheSizeCommand { get; }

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
            string.IsNullOrWhiteSpace(libraryDirectory) ? status.Directory : libraryDirectory);
        PlaybackReady?.Invoke();
        Volume = playbackService.Volume;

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

        StatusText = $"正在投屏到 {device.Name}…";
        CastStatusText = StatusText;
        try
        {
            await castService.CastAsync(device, SelectedMedia);
            CastStatusText = $"已投屏到 {device.Name}";
            StatusText = CastStatusText;
        }
        catch (Exception ex)
        {
            CastStatusText = $"投屏失败：{ex.Message}";
            StatusText = CastStatusText;
        }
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
