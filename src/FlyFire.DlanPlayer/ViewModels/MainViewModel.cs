using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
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
    private readonly IMediaSliceService mediaSliceService;
    private readonly IMediaPrepService mediaPrepService;
    private readonly IUrlMediaService urlMediaService;
    private readonly IPlaylistService playlistService;
    private readonly ILocalizationService localizationService;
    private readonly ThemeColorService themeColorService;
    private readonly IPlaybackHistoryService historyService;
    private readonly ISecondarySubtitleService secondarySubtitle;
    private readonly IFileAssociationService fileAssociationService;
    private readonly Stack<string> browseHistory = new();
    private readonly Stack<string> browsePathHistory = new();
    private readonly Random shuffleRandom = new();
    // 双击文件/命令行传进来、但播放内核还没就绪的路径，等 InitializeAsync 完成后再播
    private string? pendingOpenPath;

    // 断点续播：待跳转秒数与尝试次数（VLC 起播后才允许 Seek，靠定时器反复确认时长已知）
    private DispatcherTimer? resumeTimer;
    private long pendingResumeSeconds;
    private int resumeAttempts;
    private long lastHistoryRecordSeconds = -1;
    private DispatcherTimer? historyClearTimer;

    // 投屏状态：起点对齐 + 指令同步（播放/暂停/拖动），接收端自行播放
    private DlanDevice? castingDevice;
    private string? castingSharedUrl;
    private string? castingSlicePath;
    private bool previousMuteBeforeCast;
    private int castFailureCount;
    private CancellationTokenSource? castDiagCts;
    // 记录本次投屏的来源形态，供语言切换时重算投屏状态文案（状态字段本身只存字符串，不会自动重算）
    private bool lastCastSlice;
    private long lastCastStartSeconds;
    private bool lastCastShared;

    /// <summary>每段投屏切片的最大长度（秒）。整片复制是 4K 投屏写出数 GB、卡住数分钟的根源。</summary>
    /// <remarks>分段现在是隐藏的兜底路径：整片直投不可用时才会走到。</remarks>
    private const int CastSliceWindowSeconds = 600;

    // —— 进度换算：接收端时间轴 = 本机时间轴 - 偏移量 ——
    // 整片直投时偏移为 0（两边时间轴完全一致）；兜底的分段切片时，段内从 0 开始，偏移就是段起点。
    private long castRemoteOffsetSeconds;
    private long castingTotalSeconds;                 // 本次投出的总时长（整片=片长，分段=段长），用于状态栏显示电视进度
    private DateTime lastManualSeekUtc;
    private string castRemoteProgressText = string.Empty;
    private int shareServerPort;

    // —— 自动接续：本段播完后自动切下一段继续投，直到片尾 ——
    private string? castingSourceUri;                 // 本次投屏的源文件（本地路径），接续时用它再切片
    private long castSegmentStartSeconds;             // 当前这段在源文件里的起点
    private long castSegmentLengthSeconds;            // 0 = 整片直投，不参与自动接续
    private long castingSourceDurationSeconds;        // 源文件总时长，0 表示未知
    private DateTime castingSegmentStartedUtc;        // 本段投出时间，用于避免刚投出就被误判为播完
    private bool autoContinueRunning;

    /// <summary>投屏后状态栏右侧的「电视 12:34 / 2:02:21」，两套时间轴不再混在一起算差值。</summary>
    public string CastRemoteProgressText
    {
        get => castRemoteProgressText;
        private set => SetProperty(ref castRemoteProgressText, value);
    }

    /// <summary>投屏共享进程状态，供设置页展示（常驻进程，只有用户手动结束才退出）。</summary>
    public string ShareServerStatus => shareServerPort > 0
        ? L("ShareServerRunning", shareServerPort)
        : L("ShareServerStopped");

    private AppScene previousScene = AppScene.Welcome;
    private string currentObjectId = "0";
    private string downloadSourceLabel = string.Empty;

    // 本次播放的来源：切集只在这个上下文对应的序列里取项，磁盘存档不能抢走当前序列
    private PlaybackContext playbackContext = PlaybackContext.None;
    private DispatcherTimer? clearConfirmTimer;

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
        ILocalMediaShareService localMediaShare,
        IMediaSliceService mediaSliceService,
        IMediaPrepService mediaPrepService,
        IUrlMediaService urlMediaService,
        IPlaylistService playlistService,
        ILocalizationService localizationService,
        ThemeColorService themeColorService,
        IPlaybackHistoryService historyService,
        ISecondarySubtitleService secondarySubtitle,
        IFileAssociationService fileAssociationService)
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
        this.mediaSliceService = mediaSliceService;
        this.mediaPrepService = mediaPrepService;
        this.urlMediaService = urlMediaService;
        this.playlistService = playlistService;
        this.localizationService = localizationService;
        this.themeColorService = themeColorService;
        this.historyService = historyService;
        this.secondarySubtitle = secondarySubtitle;
        this.fileAssociationService = fileAssociationService;

        // 断点续播定时器：只创建一次，避免每次开播重复挂事件
        resumeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        resumeTimer.Tick += (_, _) => ResumeTick();

        // 启动即清一遍上次遗留的切片：以前只在「再投一次屏」时才清，
        // 用户的 cache\slices 里因此躺过 7.2 GB + 3.6 GB 的残片。
        _ = Task.Run(() => mediaSliceService.CleanupStaleSlices());
        // 整片重封装缓存（cache\cast）同样要清：半成品与过期成品每个都是几 GB
        _ = Task.Run(() => mediaPrepService.CleanupStale());

        // 外观：主题色恢复；语言在构造函数末尾统一初始化（避免早期刷新访问尚未就绪的字段）
        localizationService.LanguageChanged += () =>
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
                RefreshLocalizedTexts();
            else
                dispatcher.BeginInvoke(RefreshLocalizedTexts);
        };
        themeColorService.Restore();
        SelectedThemeColorIndex = themeColorService.SelectedIndex;

        GpuAdapters = gpuService.GetAdapters();
        selectedDecodeMode = NormalizeDecodeMode(settingsService.DecodeMode);
        selectedGpuIndex = settingsService.GpuAdapterIndex;
        // 若保存的索引越界，回退到自动
        if (selectedGpuIndex < -1 || selectedGpuIndex >= GpuAdapters.Count)
            selectedGpuIndex = -1;
        selectedGpuComboIndex = selectedGpuIndex + 1;

        // 网络 / 字幕设置载入
        discoveryWindowSeconds = settingsService.DiscoveryWindowSeconds;
        castDiscoverySeconds = settingsService.CastDiscoverySeconds;
        soapTimeoutSeconds = settingsService.SoapTimeoutSeconds;
        browsePageSize = settingsService.BrowsePageSize;
        subtitleFontSize = settingsService.SubtitleFontSize;
        subtitlePositionTop = settingsService.SubtitlePositionTop;
        subtitleShowPartial = settingsService.SubtitleShowPartial;
        playMode = (PlayMode)Math.Clamp(settingsService.PlayMode, 0, 3);
        // 播放偏好：断点续播、均衡器、音量标准化
        resumePlayback = settingsService.ResumePlayback;
        eqEnabled = settingsService.EqEnabled;
        selectedEqPresetIndex = Math.Clamp(settingsService.EqPreset, 0, EqProfiles.Count - 1);
        volumeNormalize = settingsService.VolumeNormalize;
        // 文件关联当前状态（有多少格式真正指向本播放器），设置页据此显示提示
        RefreshAssociationState();
        // 启动自动恢复上次播放列表（只填面板，不播放、不改变当前播放、不抢切集序列）
        foreach (var saved in playlistService.Load())
            PlaylistItems.Add(saved);
        PlaylistItems.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsPlaylistEmpty));
            OnPropertyChanged(nameof(PlaylistAutoSaveText));
        };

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
                // 第二条字幕与断点记录都跟随播放进度，放在同一个回调里，避免多开定时器
                SyncSecondarySubtitle(time);
                TrackHistory(time, length);
            }

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
                Apply();
            else
                dispatcher.BeginInvoke(Apply);
        };
        // 媒体自然播完：按播放模式决定切集/重播/停住。EndReached 在工作线程触发，需 Dispatcher。
        playbackService.EndReached += () =>
        {
            void Apply() => HandlePlaybackEnded();
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
                Apply();
            else
                dispatcher.BeginInvoke(Apply);
        };

        // 硬解失败自动降级：把实际生效的模式同步回设置与界面，避免用户以为设置没生效
        playbackService.DecodeFallback += mode =>
        {
            void Apply()
            {
                SelectedDecodeMode = NormalizeDecodeMode(mode);
                settingsService.DecodeMode = SelectedDecodeMode;
                settingsService.Save();
                RefreshDecodeInfo();
                StatusText = L("StatusHwFallback", DecodeInfoText);
            }

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.CheckAccess())
                Apply();
            else
                dispatcher.BeginInvoke(Apply);
        };

        InitializeCommand = new AsyncRelayCommand(InitializeAsync);
        RefreshDevicesCommand = new AsyncRelayCommand(RefreshDevicesAsync, () => !IsBusy);        ToggleShowAllDevicesCommand = new RelayCommand(() => ShowAllDevices = !ShowAllDevices);
        SelectDeviceCommand = new AsyncRelayCommand<DlanDevice>(SelectDeviceAsync);
        PlayMediaCommand = new AsyncRelayCommand<MediaItem>(item => PlayMediaAsync(item, PlaybackContext.Share));
        PlayFromPlaylistCommand = new AsyncRelayCommand<MediaItem>(item => PlayMediaAsync(item, PlaybackContext.Playlist));
        OpenLocalFileCommand = new AsyncRelayCommand(OpenLocalFileAsync);
        GoBackCommand = new AsyncRelayCommand(GoBackAsync, () => browseHistory.Count > 0);
        ReturnToPlaybackCommand = new RelayCommand(() => SetScene(AppScene.Playing), () => CanReturnToPlayback);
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
                    nowPlaying ? L("CastActionResume") : L("CastActionPause"));
            }
        });
        StopCommand = new RelayCommand(() =>
        {
            // 本机停止不影响投屏：接收端继续播放，直到用户点「停止投屏」或下一次投屏
            // 停止前落一次断点，下次打开同一媒体能接着看
            SaveHistoryPosition();
            if (IsHistoryPanelOpen)
                RefreshHistoryItems();
            // 取消尚未触发的续播跳转，否则停止后定时器仍会把进度条拉回断点并谎报"已续播"
            resumeTimer?.Stop();
            pendingResumeSeconds = 0;
            // 第二条字幕随本机停止一起卸掉，避免残留到下一部
            if (secondarySubtitle.IsLoaded)
            {
                secondarySubtitle.Unload();
                SecondarySubtitleText = string.Empty;
                OnPropertyChanged(nameof(HasSecondarySubtitle));
            }
            playbackService.Stop();
            if (IsSubtitleOn)
            {
                subtitleService.Stop();
                IsSubtitleOn = false;
                SubtitleText = string.Empty;
            }
            // 清空上次播放状态：否则投屏按钮仍认为有可投内容，会把上次播放的媒体投出去
            SelectedMedia = null;
            playbackContext = PlaybackContext.None;
            SetDefaultRightPanel();
            PlayingName = string.Empty;
            PlayingMeta = string.Empty;
            IsPlaying = false;
            IsPlaybackUnavailable = false;
            foreach (var media in MediaItems)
                media.IsPlaying = false;
            foreach (var media in PlaylistItems)
                media.IsPlaying = false;
            TimeSeconds = 0;
            LengthSeconds = 0;
            PlaybackRate = 1f;
            SetScene(AppScene.Browse);
            StatusText = L("StatusStopped");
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
        ToggleQueueCommand = new RelayCommand(ToggleQueue);
        CastToDeviceCommand = new AsyncRelayCommand<DlanDevice>(CastToDeviceAsync, _ => CanCast);
        StopCastCommand = new RelayCommand(() => StopCast());
        StopShareServerCommand = new RelayCommand(StopShareServer);
        ToggleLocalMuteCommand = new RelayCommand(ToggleLocalMute);
        ClearCacheCommand = new RelayCommand(ClearCache);
        RefreshCacheSizeCommand = new RelayCommand(RefreshCacheSize);
        ApplyDecodeSettingsCommand = new RelayCommand(ApplyDecodeSettings);
        ApplyNetworkSettingsCommand = new RelayCommand(ApplyNetworkSettings);
        ApplySubtitleSettingsCommand = new RelayCommand(ApplySubtitleSettings);
        DownloadSubtitleModelCommand = new AsyncRelayCommand(DownloadSubtitleModelAsync, () => !IsBusy);
        DeleteSubtitleModelCommand = new RelayCommand(DeleteSubtitleModel);
        PlayAddressCommand = new AsyncRelayCommand(PlayAddressAsync, () => !IsBusy);
        PickUrlCandidateCommand = new AsyncRelayCommand<UrlMediaResult>(PlayUrlCandidateAsync);
        CyclePlayModeCommand = new RelayCommand(CyclePlayMode);
        AddCurrentToPlaylistCommand = new RelayCommand(() => AddToPlaylist(SelectedMedia), () => SelectedMedia is { IsPlayable: true });
        AddToPlaylistCommand = new RelayCommand<MediaItem>(AddToPlaylist);
        RemoveFromPlaylistCommand = new RelayCommand<MediaItem>(RemoveFromPlaylist);
        ClearPlaylistCommand = new RelayCommand(ClearPlaylist);
        OpenHelpCommand = new RelayCommand(() => HelpRequested?.Invoke());
        SetThemeColorCommand = new RelayCommand<int>(SetThemeColor);
        LoadSubtitleFileCommand = new RelayCommand(LoadSubtitleFile);
        SetSubtitleTrackCommand = new RelayCommand<int>(SetSubtitleTrack);
        ShiftSubtitleDelayCommand = new RelayCommand<int>(ShiftSubtitleDelay);
        LoadSecondarySubtitleCommand = new RelayCommand(LoadSecondarySubtitle);
        ToggleSecondarySubtitleCommand = new RelayCommand(() => IsSecondarySubtitleOn = !IsSecondarySubtitleOn);
        ClearSecondarySubtitleCommand = new RelayCommand(ClearSecondarySubtitle);
        ApplyAudioSettingsCommand = new RelayCommand(ApplyAudioSettings);
        ToggleHistoryCommand = new RelayCommand(ToggleHistory);
        ResumeFromHistoryCommand = new AsyncRelayCommand<ContinueWatchingItem>(ResumeFromHistoryAsync);
        RemoveHistoryEntryCommand = new RelayCommand<ContinueWatchingItem>(RemoveHistoryEntry);
        ClearHistoryCommand = new RelayCommand(ClearHistory);
        SetDefaultPlayerCommand = new RelayCommand(SetDefaultPlayer);
        ClearDefaultPlayerCommand = new RelayCommand(ClearDefaultPlayer);

        // 语言初始化：SelectedLanguage 默认值与 settings.Language 默认值同为 "auto" 时，
        // ObservableProperty 不会触发 OnSelectedLanguageChanged，必须显式 ApplyLanguage()
        // 把文案注入 Application.Resources，否则 XAML 的 DynamicResource 全部取不到值（按钮文字空白）。
        SelectedLanguage = settingsService.Language;
        ApplyLanguage();
        DeviceStatusText = L("StatusNoDeviceYet");
        DownloadText = L("WaitingDownloadShort");
        StatusText = L("StatusPreparing");
        EmptyHintText = L("EmptyDeviceHint");
        SubtitleStatus = L("SubtitleOffShort");

        SetScene(AppScene.Download);
        SetDefaultRightPanel();
    }

    public ObservableCollection<DlanDevice> Devices { get; } = [];

    /// <summary>左栏实际显示的设备：默认只显示有 ContentDirectory 共享服务的，开关打开后显示全部。</summary>
    public IEnumerable<DlanDevice> DisplayDevices =>
        ShowAllDevices ? Devices : Devices.Where(d => d.CanBrowseShares);
    public int HiddenDeviceCount => Devices.Count(d => !d.CanBrowseShares);
    public bool HasHiddenDevices => HiddenDeviceCount > 0;
    public bool IsDeviceListEmpty => !DisplayDevices.Any();
    public string ShowAllDevicesText => ShowAllDevices
        ? L("HideNoShare")
        : L("ShowAllDevices", HiddenDeviceCount);
    public string EmptyDeviceHintText => ShowAllDevices
        ? L("EmptyDeviceAuto")
        : L("EmptyDeviceFiltered");

    public ObservableCollection<MediaItem> MediaItems { get; } = [];
    public ObservableCollection<MediaItem> PlaylistItems { get; } = [];
    public ObservableCollection<UrlMediaResult> UrlCandidates { get; } = [];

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
    [ObservableProperty] private string downloadText = string.Empty;
    [ObservableProperty] private string errorText = string.Empty;
    [ObservableProperty] private string titleContext = string.Empty;
    [ObservableProperty] private string statusText = string.Empty;
    [ObservableProperty] private string deviceStatusText = string.Empty;
    [ObservableProperty] private bool showAllDevices;
    [ObservableProperty] private string sharePathText = string.Empty;
    [ObservableProperty] private string emptyHintText = string.Empty;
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
    [ObservableProperty] private string subtitleStatus = string.Empty;
    [ObservableProperty] private string cacheSizeText = "0 MB";
    [ObservableProperty] private bool isQueuePanelOpen;
    [ObservableProperty] private string castStatusText = string.Empty;
    /// <summary>状态栏是否已有投屏提示：有投屏提示时橙色那条独占位置，白字通用状态让位，避免同一句话显示两遍。</summary>
    [ObservableProperty] private bool hasCastStatus;
    [ObservableProperty] private bool isCasting;
    [ObservableProperty] private bool isLocalMuted;

    // —— 第二条字幕 / 字幕延迟 ——
    [ObservableProperty] private string secondarySubtitleText = string.Empty;
    [ObservableProperty] private bool isSecondarySubtitleOn;
    [ObservableProperty] private string secondarySubtitleInfo = string.Empty;
    [ObservableProperty] private string subtitleDelayText = string.Empty;

    // —— 断点续播 / 音频 ——
    [ObservableProperty] private bool resumePlayback = true;
    [ObservableProperty] private bool eqEnabled;
    [ObservableProperty] private int selectedEqPresetIndex;
    [ObservableProperty] private bool volumeNormalize;

    // —— 「继续观看」右栏面板 ——
    [ObservableProperty] private bool isHistoryPanelOpen;
    [ObservableProperty] private bool isHistoryEmpty = true;
    [ObservableProperty] private bool isHistoryClearConfirming;

    /// <summary>最近 20 条断点记录，按最近播放时间倒序。</summary>
    public ObservableCollection<ContinueWatchingItem> ContinueWatchingItems { get; } = [];

    public string HistoryCountText => L("HistoryCount", ContinueWatchingItems.Count);

    public string ClearHistoryText => IsHistoryClearConfirming ? L("ConfirmClear") : L("ClearAll");

    /// <summary>右栏标题随面板切换，避免三个面板各写一份标题绑定。</summary>
    public string RightPanelTitle =>
        IsHistoryPanelOpen ? L("ContinueWatching")
        : IsQueuePanelOpen ? L("Playlist")
        : SharePathText;

    /// <summary>共享列表只在「播放列表」「继续观看」都未打开时显示。</summary>
    public bool IsSharePanelVisible => !IsQueuePanelOpen && !IsHistoryPanelOpen;

    partial void OnIsQueuePanelOpenChanged(bool value) => NotifyRightPanelState();

    partial void OnIsHistoryPanelOpenChanged(bool value) => NotifyRightPanelState();

    partial void OnIsHistoryClearConfirmingChanged(bool value) => OnPropertyChanged(nameof(ClearHistoryText));

    private void NotifyRightPanelState()
    {
        OnPropertyChanged(nameof(RightPanelTitle));
        OnPropertyChanged(nameof(IsSharePanelVisible));
    }

    // —— 文件关联 ——
    [ObservableProperty] private bool isDefaultPlayer;

    /// <summary>已真正指向本播放器的扩展名数量（Win10/11 上不可能 31 个全中）。</summary>
    [ObservableProperty] private int associatedExtensionCount;

    /// <summary>声明支持的扩展名总数。</summary>
    [ObservableProperty] private int associationExtensionTotal;

    /// <summary>设置页展示的「当前状态」文案：全中是"已设为默认"，部分生效回显 x/31。</summary>
    public string AssociationHint => AssociatedExtensionCount switch
    {
        0 => L("AssocNotDefault"),
        var n when n >= AssociationExtensionTotal => L("AssocIsDefault"),
        var n => L("AssocPartial", n, AssociationExtensionTotal)
    };

    /// <summary>已声明的扩展名清单，设置页直接铺出来给用户看，不用猜「到底支持哪些」。</summary>
    public string AssociationExtensionsText => string.Join(" ", fileAssociationService.Extensions);

    partial void OnIsDefaultPlayerChanged(bool value) => OnPropertyChanged(nameof(AssociationHint));
    partial void OnAssociatedExtensionCountChanged(int value) => OnPropertyChanged(nameof(AssociationHint));
    partial void OnAssociationExtensionTotalChanged(int value) => OnPropertyChanged(nameof(AssociationHint));

    /// <summary>重新读取注册表，刷新「哪些格式已经真正用本播放器打开」的统计。</summary>
    private void RefreshAssociationState()
    {
        var (matched, total) = fileAssociationService.DefaultCoverage;
        AssociationExtensionTotal = total;
        AssociatedExtensionCount = matched;
        IsDefaultPlayer = matched > 0;
    }

    /// <summary>可选字幕轨（“关闭” + 内嵌轨 + 运行中加载的外挂轨）。菜单打开时读取。</summary>
    public IReadOnlyList<SubtitleTrackOption> SubtitleTracks => playbackService.GetSubtitleTracks();

    /// <summary>均衡器预设名（随界面语言刷新）。</summary>
    public IReadOnlyList<string> EqPresetNames => EqProfiles.All.Select(profile => L($"Eq_{profile.Key}")).ToList();

    /// <summary>已载入第二条字幕的文件名；未载入为空。</summary>
    public string SecondarySubtitleName => secondarySubtitle.FileName;

    public bool HasSecondarySubtitle => secondarySubtitle.IsLoaded;

    /// <summary>勾选断点续播即时保存（不需要按「应用」）。</summary>
    partial void OnResumePlaybackChanged(bool value)
    {
        settingsService.ResumePlayback = value;
        settingsService.Save();
    }


    // 解码设置
    public IReadOnlyList<string> DecodeModes { get; } = ["auto", "d3d11va", "dxva2", "none"];
    public IReadOnlyList<GpuOption> GpuAdapters { get; }
    [ObservableProperty] private string selectedDecodeMode = "auto";
    [ObservableProperty] private int selectedGpuIndex = -1;
    // 显卡下拉框的 UI 索引：0=自动，1..N 对应 DXGI 适配器索引 0..N-1
    [ObservableProperty] private int selectedGpuComboIndex;
    [ObservableProperty] private string decodeInfoText = string.Empty;

    // 网络设置（绑定到设置页，保存后写入 settings.json 并作用于服务层）
    [ObservableProperty] private int discoveryWindowSeconds = 8;
    [ObservableProperty] private int castDiscoverySeconds = 3;
    [ObservableProperty] private int soapTimeoutSeconds = 15;
    [ObservableProperty] private int browsePageSize = 1000;

    // AI 字幕设置（即时生效）
    [ObservableProperty] private int subtitleFontSize = 20;
    [ObservableProperty] private bool subtitlePositionTop;
    [ObservableProperty] private bool subtitleShowPartial = true;

    // 地址栏
    [ObservableProperty] private string addressText = string.Empty;
    [ObservableProperty] private bool isAddressBusy;
    public bool CanPlayAddress => !IsAddressBusy;
    public bool HasUrlCandidates => UrlCandidates.Count > 0;

    // 播放模式与播放列表
    [ObservableProperty] private PlayMode playMode = PlayMode.ListLoop;
    public string PlayModeText => PlayMode switch
    {
        PlayMode.ListLoop => L("ModeListLoop"),
        PlayMode.Sequential => L("ModeSequential"),
        PlayMode.SingleLoop => L("ModeSingleLoop"),
        PlayMode.Shuffle => L("ModeShuffle"),
        _ => L("ModeListLoop")
    };
    /// <summary>供 XAML DataTrigger 切换模式图标（避免枚举与字符串转换的歧义）。</summary>
    public string PlayModeKey => PlayMode.ToString();
    public string PlayModeToolTip => L("PlayModeTip", PlayModeText);
    public bool IsPlaylistEmpty => PlaylistItems.Count == 0;
    public string PlaylistAutoSaveText => L("AutoSave", PlaylistItems.Count);
    public string ClearButtonText => IsClearConfirming ? L("ConfirmClear") : L("ClearPlaylist");
    [ObservableProperty] private bool isClearConfirming;

    partial void OnIsClearConfirmingChanged(bool value) => OnPropertyChanged(nameof(ClearButtonText));

    partial void OnShowAllDevicesChanged(bool value) => NotifyDeviceListChanged();

    /// <summary>设备集合或显示开关变化时统一刷新左栏视图与状态文案。</summary>
    private void NotifyDeviceListChanged()
    {
        OnPropertyChanged(nameof(DisplayDevices));
        OnPropertyChanged(nameof(HiddenDeviceCount));
        OnPropertyChanged(nameof(HasHiddenDevices));
        OnPropertyChanged(nameof(IsDeviceListEmpty));
        OnPropertyChanged(nameof(ShowAllDevicesText));
        OnPropertyChanged(nameof(EmptyDeviceHintText));
        UpdateDeviceStatusText();
    }

    private void UpdateDeviceStatusText()
    {
        var total = Devices.Count;
        var browsable = Devices.Count(d => d.CanBrowseShares);
        var hidden = total - browsable;
        DeviceStatusText = total == 0
            ? L("EmptyDeviceAuto")
            : browsable == 0
                ? L("DeviceStatusNoShare", total)
                : ShowAllDevices
                    ? L("DeviceStatusPlain", total, browsable)
                    : L("DeviceStatusHidden", total, browsable, hidden);
    }

    partial void OnSelectedGpuComboIndexChanged(int value) => SelectedGpuIndex = value - 1;
    partial void OnIsLocalMutedChanged(bool value) => OnPropertyChanged(nameof(LocalSoundButtonText));
    partial void OnIsAddressBusyChanged(bool value) => OnPropertyChanged(nameof(CanPlayAddress));
    partial void OnPlayModeChanged(PlayMode value)
    {
        OnPropertyChanged(nameof(PlayModeText));
        OnPropertyChanged(nameof(PlayModeKey));
        OnPropertyChanged(nameof(PlayModeToolTip));
    }
    partial void OnCastStatusTextChanged(string value) => HasCastStatus = !string.IsNullOrWhiteSpace(value);
    partial void OnIsCastingChanged(bool value)
    {
        OnPropertyChanged(nameof(CastButtonText));
        OnPropertyChanged(nameof(CastingDeviceUsn));
        OnPropertyChanged(nameof(CanCast));
        OnPropertyChanged(nameof(CastButtonToolTip));
        CastToDeviceCommand.NotifyCanExecuteChanged();
    }
    /// <summary>设置存储，供窗口层读写界面尺寸这类不属于播放状态的偏好。</summary>
    public ISettingsService Settings => settingsService;

    /// <summary>浏览共享目录时是否显示「返回播放」：有正在播放的媒体且当前不在播放画面。</summary>
    public bool CanReturnToPlayback => SelectedMedia is not null &&
        Scene is not (AppScene.Playing or AppScene.Fullscreen);

    partial void OnSelectedMediaChanged(MediaItem? value)
    {
        OnPropertyChanged(nameof(CanCast));
        OnPropertyChanged(nameof(CastButtonToolTip));
        OnPropertyChanged(nameof(CanReturnToPlayback));
        CastToDeviceCommand.NotifyCanExecuteChanged();
        AddCurrentToPlaylistCommand.NotifyCanExecuteChanged();
        ReturnToPlaybackCommand.NotifyCanExecuteChanged();
    }
    partial void OnSceneChanged(AppScene value)
    {
        OnPropertyChanged(nameof(CanCast));
        OnPropertyChanged(nameof(CastButtonToolTip));
        OnPropertyChanged(nameof(CanReturnToPlayback));
        CastToDeviceCommand.NotifyCanExecuteChanged();
        ReturnToPlaybackCommand.NotifyCanExecuteChanged();
    }

    /// <summary>界面显示的版本号，统一带 Ver：前缀（协议 User-Agent 仍用 AppVersion.Display 原值）。</summary>
    public string VersionText => $"Ver：{AppVersion.Display}";
    public IPlaybackService PlaybackService => playbackService;

    // 时间绑定为字符串：long 秒数无法直接用 StringFormat=mm\:ss（对数字无效，会输出字面文字）
    public string TimeText => FormatTime(TimeSeconds);
    public string LengthText => FormatTime(LengthSeconds);

    // 无内容时给一个非零最小值，避免 Slider.Maximum=0 时滑块跑到右端；有内容时用真实时长
    public double SeekMaximum => LengthSeconds > 0 ? LengthSeconds : 1;

    /// <summary>投屏时本地静音开关文案：当前静音则点一下恢复声音。</summary>
    public string LocalSoundButtonText => IsLocalMuted ? L("LocalSound") : L("LocalMute");

    /// <summary>投屏按钮文字：投屏中显示「停止投屏」（点击直接停止），否则「投屏」（点击弹设备菜单）。</summary>
    public string CastButtonText => IsCasting ? L("StopCast") : L("Cast");

    /// <summary>
    /// 投屏按钮/菜单是否可用：投屏中始终可用（可停止/切换）；否则仅本机处于播放或全屏场景、
    /// 且有可播媒体时可用，避免本机未播放时把上次播放的媒体投出去。
    /// </summary>
    public bool CanCast => IsCasting ||
        (Scene is AppScene.Playing or AppScene.Fullscreen && SelectedMedia is { IsPlayable: true });

    /// <summary>当前投屏设备的 USN，供按钮菜单标注「投屏中」。</summary>
    public string? CastingDeviceUsn => castingDevice?.Usn;

    /// <summary>投屏按钮提示：不可用时说明原因，可用时说明操作。</summary>
    public string CastButtonToolTip => IsCasting
        ? L("CastTipCasting")
        : CanCast
            ? L("CastTipReady")
            : L("CastTipNoPlay");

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

        // 时长未知（LengthSeconds<=0）时不能钳到 0：直播/HLS/未知时长源的 Length 一直是 0，
        // 钳位会把任何拖动都变成"回到 0 秒"。只在已知时长时才限制上界。
        var seconds = LengthSeconds > 0
            ? (long)Math.Clamp(Math.Round(value), 0, LengthSeconds)
            : (long)Math.Max(0, Math.Round(value));

        // 保存跳转前的播放状态：部分播放器在 Seek 后会自行恢复播放，需显式还原用户原状态
        var wasPlaying = playbackService.IsPlaying;
        playbackService.Time = seconds;
        TimeSeconds = seconds;
        // Seek 若意外改变了播放/暂停状态，切换一次还原为用户原来的状态
        if (playbackService.IsPlaying != wasPlaying)
            playbackService.PlayPause();

        // 指令同步：投屏中用户拖动进度条时推一次 Seek，并读回校验；
        // 不做周期性纠偏，避免接收端反复缓冲卡顿。整片直投时电视时间轴 = 本机时间轴，
        // 拖到哪里电视就直接跳到哪里；这里记下时间，20 秒内不做「播完」判定（防止拖动被误判成播完）。
        var device = castingDevice;
        if (IsCasting && device is not null)
        {
            lastManualSeekUtc = DateTime.UtcNow;
            _ = PushCastSeekWithVerifyAsync(device, Math.Max(0, seconds - castRemoteOffsetSeconds));
        }
    }

    /// <summary>投屏跳转：推一次 Seek 后读回位置校验，偏差记入 cast.log（只读验证，不做周期纠偏）。</summary>
    private async Task PushCastSeekWithVerifyAsync(DlanDevice device, long seconds)
    {
        try
        {
            await castService.SeekAsync(device, seconds);
            await Task.Delay(500);
            var actual = await castService.GetPositionSecondsAsync(device);
            CastLog.Write($"投屏跳转：目标={seconds}s 读回={actual?.ToString() ?? "不支持"}");
            if (actual is not null && Math.Abs(actual.Value - seconds) > 3)
                CastLog.Write($"投屏跳转读回偏差>{3}s（设备可能不支持 Seek，未自动重发以避免反复缓冲）");
        }
        catch (Exception ex)
        {
            CastLog.Write($"投屏跳转失败：{ex.Message}");
        }
    }

    partial void OnTimeSecondsChanged(long value) => OnPropertyChanged(nameof(TimeText));
    partial void OnLengthSecondsChanged(long value)
    {
        OnPropertyChanged(nameof(LengthText));
        OnPropertyChanged(nameof(SeekMaximum));
    }

    public IAsyncRelayCommand InitializeCommand { get; }
    public IAsyncRelayCommand RefreshDevicesCommand { get; }
    public IRelayCommand ToggleShowAllDevicesCommand { get; }
    public IAsyncRelayCommand<DlanDevice> SelectDeviceCommand { get; }
    public IAsyncRelayCommand<MediaItem> PlayMediaCommand { get; }
    public IAsyncRelayCommand<MediaItem> PlayFromPlaylistCommand { get; }
    public IAsyncRelayCommand OpenLocalFileCommand { get; }
    public IAsyncRelayCommand GoBackCommand { get; }
    public IRelayCommand PlayPauseCommand { get; }
    public IRelayCommand StopCommand { get; }
    public IRelayCommand PreviousCommand { get; }
    public IRelayCommand NextCommand { get; }
    public IRelayCommand<double> SeekCommand { get; }
    public IRelayCommand<double> VolumeCommand { get; }
    public IRelayCommand ToggleFullscreenCommand { get; }
    public IRelayCommand ReturnToPlaybackCommand { get; }
    public IAsyncRelayCommand RetryDownloadCommand { get; }
    public IRelayCommand OpenSettingsCommand { get; }
    public IRelayCommand OpenAboutCommand { get; }
    public IRelayCommand<float> SetRateCommand { get; }
    public IAsyncRelayCommand ToggleSubtitleCommand { get; }
    public IRelayCommand ToggleQueueCommand { get; }
    public IAsyncRelayCommand<DlanDevice> CastToDeviceCommand { get; }
    public IRelayCommand StopCastCommand { get; }
    public IRelayCommand StopShareServerCommand { get; }
    public IRelayCommand ToggleLocalMuteCommand { get; }
    public IRelayCommand ClearCacheCommand { get; }
    public IRelayCommand RefreshCacheSizeCommand { get; }
    public IRelayCommand ApplyDecodeSettingsCommand { get; }
    public IRelayCommand ApplyNetworkSettingsCommand { get; }
    public IRelayCommand ApplySubtitleSettingsCommand { get; }
    public IAsyncRelayCommand DownloadSubtitleModelCommand { get; }
    public IRelayCommand DeleteSubtitleModelCommand { get; }
    public IAsyncRelayCommand PlayAddressCommand { get; }
    public IRelayCommand<UrlMediaResult> PickUrlCandidateCommand { get; }
    public IRelayCommand CyclePlayModeCommand { get; }
    public IRelayCommand AddCurrentToPlaylistCommand { get; }
    public IRelayCommand<MediaItem> AddToPlaylistCommand { get; }
    public IRelayCommand<MediaItem> RemoveFromPlaylistCommand { get; }
    public IRelayCommand ClearPlaylistCommand { get; }
    public IRelayCommand OpenHelpCommand { get; }
    public IRelayCommand<int> SetThemeColorCommand { get; }

    // —— 字幕 / 音频 / 续播 ——
    public IRelayCommand LoadSubtitleFileCommand { get; }
    public IRelayCommand<int> SetSubtitleTrackCommand { get; }
    public IRelayCommand<int> ShiftSubtitleDelayCommand { get; }
    public IRelayCommand LoadSecondarySubtitleCommand { get; }
    public IRelayCommand ToggleSecondarySubtitleCommand { get; }
    public IRelayCommand ClearSecondarySubtitleCommand { get; }
    public IRelayCommand ApplyAudioSettingsCommand { get; }

    // —— 继续观看 ——
    public IRelayCommand ToggleHistoryCommand { get; }
    public IAsyncRelayCommand<ContinueWatchingItem> ResumeFromHistoryCommand { get; }
    public IRelayCommand<ContinueWatchingItem> RemoveHistoryEntryCommand { get; }
    public IRelayCommand ClearHistoryCommand { get; }

    // —— 文件关联 ——
    public IRelayCommand SetDefaultPlayerCommand { get; }
    public IRelayCommand ClearDefaultPlayerCommand { get; }

    public event Action? SettingsRequested;
    public event Action? AboutRequested;
    public event Action? HelpRequested;
    public event Action? PlaybackReady;

    // —— 外观：主题色与界面语言 ——
    public IReadOnlyList<string> ThemeColorNames => themeColorService.Names;
    public IReadOnlyList<string> ThemeColorHexes =>
        ["#FF6B35", "#E5484D", "#F2557A", "#A855F7", "#6366F1", "#3B82F6", "#0EA5E9",
         "#06B6D4", "#10B981", "#84CC16", "#F59E0B", "#FB923C", "#2DD4BF", "#EC4899", "#D4D4D4"];
    public IReadOnlyList<string> LanguageCodes => localizationService.SupportedLanguages;

    [ObservableProperty] private int selectedThemeColorIndex;
    [ObservableProperty] private string selectedLanguage = "auto";

    public string SelectedLanguageDisplay => localizationService.GetDisplayName(SelectedLanguage);
    public bool IsRightToLeft => localizationService.IsRightToLeft;
    public System.Windows.FlowDirection CurrentFlowDirection =>
        IsRightToLeft ? System.Windows.FlowDirection.RightToLeft : System.Windows.FlowDirection.LeftToRight;
    public string LanguageToolTip => L("UiLanguage");

    /// <summary>本地化文案快捷入口（VM 动态文案复用）。</summary>
    /// <summary>本地化文案入口（XAML 后台菜单/窗口共用）。</summary>
    public string L(string key, params object[] args) => localizationService.Get(key, args);

    private void ApplyLanguage()
    {
        localizationService.SetLanguage(SelectedLanguage);
        OnPropertyChanged(nameof(IsRightToLeft));
        OnPropertyChanged(nameof(CurrentFlowDirection));
        OnPropertyChanged(nameof(SelectedLanguageDisplay));
    }

    private void SetThemeColor(int index) => SelectedThemeColorIndex = index;

    /// <summary>语言切换后重算所有由 VM 提供的动态文案。</summary>
    private void RefreshLocalizedTexts()
    {
        OnPropertyChanged(nameof(ShowAllDevicesText));
        OnPropertyChanged(nameof(EmptyDeviceHintText));
        OnPropertyChanged(nameof(DeviceStatusText));
        OnPropertyChanged(nameof(PlayModeToolTip));
        OnPropertyChanged(nameof(CastButtonToolTip));
        OnPropertyChanged(nameof(SubtitleStatus));
        OnPropertyChanged(nameof(PlaylistAutoSaveText));
        OnPropertyChanged(nameof(ClearButtonText));
        OnPropertyChanged(nameof(ClearHistoryText));
        OnPropertyChanged(nameof(RightPanelTitle));
        OnPropertyChanged(nameof(AssociationHint));
        // 「继续观看」的条目文案是构造时算好的，切语言要整表重建
        if (IsHistoryPanelOpen)
            RefreshHistoryItems();
        else
            OnPropertyChanged(nameof(HistoryCountText));
        OnPropertyChanged(nameof(LocalSoundButtonText));
        OnPropertyChanged(nameof(PlayModeText));
        OnPropertyChanged(nameof(ThemeColorNames));
        OnPropertyChanged(nameof(LanguageCodes));
        // 均衡器预设名与字幕延迟文案由 L() 拼出，语言切换必须显式重算
        OnPropertyChanged(nameof(EqPresetNames));
        OnPropertyChanged(nameof(SubtitleDelayText));
        OnPropertyChanged(nameof(SecondarySubtitleInfo));
        // 这些是存储字段，只发通知不会重算；必须按当前状态重新生成文案
        RefreshTitleContext();
        RefreshStatusTexts();
        // CastButtonText 是只读计算属性，语言切换不会自动发通知，必须显式刷新
        OnPropertyChanged(nameof(CastButtonText));
        foreach (var device in Devices)
            device.RefreshLocalization();
        if (!IsSubtitleOn) SubtitleStatus = L("SubtitleOffShort");
        RefreshDecodeInfo();
        UpdateDeviceStatusText();
    }

    /// <summary>用当前场景重算窗口标题后缀（与 SetScene 保持一致）。</summary>
    private void RefreshTitleContext()
    {
        TitleContext = Scene switch
        {
            AppScene.Download => L("FirstUse"),
            AppScene.Welcome => L("WelcomeUse"),
            AppScene.Fullscreen => string.IsNullOrWhiteSpace(PlayingName) ? L("FullscreenScene") : $"· {PlayingName}",
            AppScene.Browse => string.IsNullOrWhiteSpace(SharePathText) ? L("ShareScene") : $"· {SharePathText}",
            _ => string.IsNullOrWhiteSpace(PlayingName) ? L("PlayingScene") : $"· {PlayingName}"
        };
    }

    /// <summary>切语言时按当前播放/投屏/浏览状态重算状态栏文案，避免残留旧语言。</summary>
    private void RefreshStatusTexts()
    {
        // 投屏中：CastStatusText 与 StatusText 都按记录的状态重算
        if (IsCasting && castingDevice is not null)
        {
            RefreshCastStatusText();
            return;
        }
        if (IsPlaybackUnavailable)
        {
            StatusText = L("StatusNoPlayableUrl");
        }
        else if (IsPlaying && !string.IsNullOrWhiteSpace(PlayingName))
        {
            StatusText = L("StatusPlaying", PlayingName);
        }
        else if (Scene == AppScene.Browse && IsShareEmpty)
        {
            EmptyHintText = L("EmptyShareHint");
            StatusText = EmptyHintText;
        }
        else
        {
            StatusText = L("StatusStopped");
        }
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(EmptyHintText));
        OnPropertyChanged(nameof(CastStatusText));
    }

    /// <summary>投屏中切语言时，用记录的设备/起点/分享状态重算投屏状态栏（字段只存字符串，不会自动重算）。</summary>
    private void RefreshCastStatusText()
    {
        if (!IsCasting || castingDevice is null)
            return;
        var prefix = lastCastSlice
            ? L("CastFromSlice", lastCastStartSeconds, castingDevice.Name) + L("CastSliceWindow", CastSliceWindowSeconds / 60)
            : L("CastWholeFile", castingDevice.Name);
        CastStatusText = prefix + L("CastNote") + (lastCastShared ? L("LocalFileShared") : string.Empty);
        StatusText = CastStatusText;
    }

    partial void OnSelectedThemeColorIndexChanged(int value) => themeColorService.Apply(value);
    partial void OnSelectedLanguageChanged(string value)
    {
        settingsService.Language = value;
        settingsService.Save();
        ApplyLanguage();
        RefreshLocalizedTexts();
    }

    private async Task InitializeAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        ErrorText = string.Empty;
        SetScene(AppScene.Download);
        StatusText = L("StatusPreparing");
        DownloadText = L("DlChecking");

        var statusProgress = new Progress<string>(message =>
        {
            DownloadText = message;
            // 源名由服务单独暴露，避免从本地化后的状态文案中反解（多语言下文案格式不同）
            var label = runtimeService.ActiveSourceLabel;
            downloadSourceLabel = string.IsNullOrWhiteSpace(label) ? string.Empty : $" · {label}";
        });

        var progress = new Progress<int>(value =>
        {
            DownloadProgress = value;
            DownloadText = value >= 100 ? L("DlVerifying") : L("DlProgress", value, downloadSourceLabel);
        });

        var status = await runtimeService.EnsureRuntimeAsync(progress, statusProgress);
        if (!status.IsReady)
        {
            ErrorText = string.IsNullOrWhiteSpace(status.Error)
                ? L("RuntimeNotReadyHint")
                : status.Error;
            DownloadText = L("DlFailed");
            StatusText = L("StatusRuntimeNotReady");
            IsBusy = false;
            return;
        }

        RuntimePath = status.LibraryPath;
        IsRuntimeReady = true;
        var libraryDirectory = Path.GetDirectoryName(status.LibraryPath);
        playbackService.Initialize(
            string.IsNullOrWhiteSpace(libraryDirectory) ? status.Directory : libraryDirectory,
            SelectedDecodeMode, SelectedGpuIndex, EqEnabled, SelectedEqPresetIndex, VolumeNormalize,
            settingsService.AudioDeviceId);
        PlaybackReady?.Invoke();
        Volume = playbackService.Volume;
        RefreshDecodeInfo();

        SetScene(AppScene.Welcome);
        RefreshCacheSize();
        await DiscoverInternalAsync();
        IsBusy = false;

        // 启动时通过「打开方式」/命令行带进来的文件，内核就绪后再播
        if (pendingOpenPath is not null)
            await PlayPendingPathAsync();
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
        DeviceStatusText = L("StatusDiscoveringDevices");
        StatusText = L("StatusDiscoveringDevices");

        try
        {
            var devices = await discoveryService.DiscoverAsync();
            Devices.Clear();
            foreach (var device in devices)
                Devices.Add(device);

            NotifyDeviceListChanged();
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
                    EmptyHintText = L("StatusNoBrowseService");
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
            DeviceStatusText = L("StatusDiscoverFail", ex.Message);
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
                ? L("DeviceIsReceiver", device.Name)
                : L("DeviceNoService", device.Name);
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
        // 例外：用户主动浏览共享目录时，右栏回到共享内容面板（不强制显示播放列表）
        IsQueuePanelOpen = false;
        StatusText = L("StatusReadingShare");
        try
        {
            // 自动翻页：设备的 ContentDirectory 一次只给一页（RequestedCount 上限 5000），
            // 以前只取第一页，目录里超过一页的条目会静默消失。这里按 StartingIndex 拉到总数为准，
            // 最多 20 页兜底，防止设备返回异常 TotalMatches 时死循环。
            // 设备不报总数、但返回的条目填满一页时，也再探一页（下一页为空即结束）。
            var shares = new List<MediaItem>();
            var page = await shareService.GetSharesAsync(device, objectId);
            shares.AddRange(page.Items);
            // 是否还有下一页只认服务端给的 TotalMatches（设备不报总数时它已按"本页是否装满"推断过），
            // 这里不再另设阈值，避免和「共享每页条数」设置打架。
            var mayHaveMore = shares.Count < page.TotalMatches;
            for (var guard = 0; guard < 20 && mayHaveMore; guard++)
            {
                var next = await shareService.GetSharesAsync(device, objectId, shares.Count);
                if (next.Items.Count == 0)
                    break;
                shares.AddRange(next.Items);
                mayHaveMore = shares.Count < next.TotalMatches;
            }

            MediaItems.Clear();
            foreach (var item in shares)
                MediaItems.Add(item);

            currentObjectId = objectId;
            SharePathText = pathText;
            IsShareEmpty = MediaItems.Count == 0;
            EmptyHintText = IsShareEmpty ? L("EmptyShareHint") : string.Empty;
            EnterBrowseScene();
            StatusText = IsShareEmpty ? EmptyHintText : L("StatusDirItems", pathText, MediaItems.Count);
        }
        catch (Exception ex)
        {
            MediaItems.Clear();
            IsShareEmpty = true;
            EmptyHintText = L("StatusReadFail", ex.Message);
            SharePathText = pathText;
            EnterBrowseScene();
            StatusText = EmptyHintText;
        }
    }

    /// <summary>
    /// 浏览共享目录时：若中间正显示播放画面（有媒体且处于播放/全屏），保留画面不切 Browse；
    /// 只有空闲时才进海报墙。右栏共享列表照常刷新，播放不受影响。
    /// </summary>
    private void EnterBrowseScene()
    {
        if (SelectedMedia is not null && Scene is AppScene.Playing or AppScene.Fullscreen)
            return;
        SetScene(AppScene.Browse);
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

    /// <summary>context 为 null 时保持当前上下文（内部切集用）；命令调用时显式传入来源。</summary>
    private async Task PlayMediaAsync(MediaItem? item, PlaybackContext? context = null)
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
            StatusText = L("StatusNoPlayableUrl");
            IsPlaybackUnavailable = true;
            return;
        }

        // 播放列表/历史里存的是路径，文件可能已被移动或删除。以前直接 Play，
        // libVLC 静默失败，界面却已切到「正在播放」并停在 0:00，用户只会以为程序坏了。
        if (IsMissingLocalFile(item.Uri))
        {
            ShowPlaybackUnavailable(item.Name, L("StatusFileMissing", item.Name));
            return;
        }

        // 只有真正开播才切换上下文；点文件夹浏览不影响当前播放序列
        if (context.HasValue)
        {
            playbackContext = context.Value;
            SetDefaultRightPanel();
        }

        foreach (var media in MediaItems)
            media.IsPlaying = ReferenceEquals(media, item);
        foreach (var media in PlaylistItems)
            media.IsPlaying = ReferenceEquals(media, item);

        SelectedMedia = item;
        PlayingName = item.Name;
        PlayingMeta = $"{item.Source} · {item.Meta}";
        IsPlaybackUnavailable = false;
        SubtitleText = string.Empty;
        // 换片时必须卸掉上一部的第二条字幕，否则 SyncSecondarySubtitle 会按新片时间叠加旧字幕
        if (secondarySubtitle.IsLoaded)
        {
            secondarySubtitle.Unload();
            SecondarySubtitleText = string.Empty;
            OnPropertyChanged(nameof(HasSecondarySubtitle));
        }
        // 换片不影响投屏：接收端继续播放当前投屏内容，直到用户点「停止投屏」或下一次投屏
        playbackService.Play(item);
        playbackService.Rate = PlaybackRate;
        SetScene(AppScene.Playing);
        StatusText = L("StatusPlaying", item.Name);
        // 有断点就从上次位置接着播；没有则正常从头开始
        ArmResume(item);
    }

    private async Task OpenLocalFileAsync()
    {
        var path = fileDialogService.OpenMediaFile();
        if (string.IsNullOrWhiteSpace(path))
            return;

        await PlayMediaAsync(new MediaItem
        {
            Name = Path.GetFileName(path),
            Meta = L("LocalFileMeta"),
            Source = L("LocalSource"),
            Uri = path
        }, PlaybackContext.Local);
    }

    /// <summary>地址栏：直链直接播放；网页则列出提取到的视频候选供选择。</summary>
    private async Task PlayAddressAsync()
    {
        var input = AddressText?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            StatusText = L("StatusEnterUrl");
            return;
        }

        IsAddressBusy = true;
        UrlCandidates.Clear();
        OnPropertyChanged(nameof(HasUrlCandidates));
        StatusText = L("StatusParsingUrl");
        try
        {
            var results = await urlMediaService.ResolveAsync(input);
            if (results.Count == 0)
            {
                StatusText = L("StatusNoParsedUrl");
                return;
            }

            var direct = results.Where(r => r.IsDirect).ToList();
            if (direct.Count == 1 && results.Count == 1)
            {
                // 单一结果（直链，或页面只提取到一个视频）：直接播放
                await PlayUrlCandidateAsync(direct[0]);
                return;
            }

            if (direct.Count == 0)
            {
                StatusText = results[0].Message;
                return;
            }

            // 多个候选：列出供选择
            foreach (var result in direct)
                UrlCandidates.Add(result);
            OnPropertyChanged(nameof(HasUrlCandidates));
            StatusText = L("StatusFoundVideos", direct.Count);
        }
        catch (Exception ex)
        {
            StatusText = L("StatusParseFail", ex.Message);
        }
        finally
        {
            IsAddressBusy = false;
        }
    }

    private async Task PlayUrlCandidateAsync(UrlMediaResult? result)
    {
        if (result is null || !result.IsDirect)
            return;

        var item = urlMediaService.ToMediaItem(result);
        UrlCandidates.Clear();
        OnPropertyChanged(nameof(HasUrlCandidates));
        // 地址栏播放不影响投屏：接收端继续播放当前内容
        await PlayMediaAsync(item, PlaybackContext.Url);
        StatusText = L("StatusPlayingNetwork", item.Name);
    }

    private void Previous() => PlayAdjacent(-1);

    private void Next() => PlayAdjacent(1);

    /// <summary>本次播放所属序列，与磁盘存档、右栏面板是否装载无关。</summary>
    /// <summary>
    /// 按播放来源设置右栏默认面板：仅 DLAN 共享显示共享内容，其余显示播放列表。
    /// 只在播放来源确定、停止、启动时调用；用户手动切换后不再被强制覆盖。
    /// </summary>
    /// <summary>
    /// 默认面板：播放共享内容显示共享列表，其余场景显示播放列表。
    /// 「继续观看」是临时打开的视图，开播时收起，避免用户点完续播还停在列表里。
    /// </summary>
    private void SetDefaultRightPanel()
    {
        IsHistoryPanelOpen = false;
        IsQueuePanelOpen = playbackContext != PlaybackContext.Share;
    }

    private IReadOnlyList<MediaItem> CurrentPlaySequence => playbackContext switch
    {
        PlaybackContext.Share => MediaItems,
        PlaybackContext.Playlist => PlaylistItems,
        PlaybackContext.Local or PlaybackContext.Url =>
            SelectedMedia is { IsPlayable: true } ? [SelectedMedia] : [],
        _ => []
    };

    private bool IsSingleItemContext => playbackContext is PlaybackContext.Local or PlaybackContext.Url;

    /// <summary>从当前上下文的序列里取可播放项，按当前模式决定下一条/上一条。</summary>
    private void PlayAdjacent(int direction)
    {
        var playable = CurrentPlaySequence.Where(item => item.IsPlayable).ToList();
        if (playable.Count == 0)
        {
            StatusText = L("StatusNoSwitchContent");
            return;
        }
        if (IsSingleItemContext)
        {
            StatusText = L("StatusSingleFile");
            return;
        }

        if (PlayMode == PlayMode.Shuffle)
        {
            PlayShuffle(playable);
            return;
        }

        var index = SelectedMedia is null ? 0 : playable.IndexOf(SelectedMedia);
        if (index < 0)
            index = 0;
        var target = index + direction;

        // 顺序模式：到边界停住，不绕回；单曲循环只影响自动播完，手动上下条仍按循环走
        if (PlayMode == PlayMode.Sequential && (target < 0 || target >= playable.Count))
        {
            StatusText = direction > 0 ? L("StatusLastItem") : L("StatusFirstItem");
            return;
        }

        // 内部切集直接调用，保持当前播放上下文，不按来源重新判定
        _ = PlayMediaAsync(playable[(target + playable.Count) % playable.Count]);
    }

    /// <summary>随机抽一条，尽量避开当前播放项。</summary>
    private void PlayShuffle(IList<MediaItem> playable)
    {
        if (playable.Count == 0)
            return;
        if (playable.Count == 1)
        {
            _ = PlayMediaAsync(playable[0]);
            return;
        }
        var current = SelectedMedia is null ? -1 : playable.IndexOf(SelectedMedia);
        var target = shuffleRandom.Next(playable.Count - 1);
        if (target >= current)
            target++; // 跳过当前项
        _ = PlayMediaAsync(playable[target]);
    }

    /// <summary>媒体自然播完：按模式切集/重播/停住。</summary>
    private void HandlePlaybackEnded()
    {
        // 播完就清掉断点，否则下次打开会直接跳到结尾
        if (SelectedMedia is not null)
            historyService.ClearPosition(SelectedMedia.Uri);
        if (IsHistoryPanelOpen)
            RefreshHistoryItems();

        var playable = CurrentPlaySequence.Where(item => item.IsPlayable).ToList();
        if (playable.Count == 0)
            return;

        // 本地文件 / 地址栏单条：播完停住（单曲循环仍重播当前），不跳到播放列表或共享列表
        if (IsSingleItemContext)
        {
            if (PlayMode == PlayMode.SingleLoop && SelectedMedia is not null)
            {
                playbackService.Play(SelectedMedia);
                StatusText = L("StatusSingleReplay", SelectedMedia.Name);
            }
            else
            {
                StatusText = L("StatusPlayDone");
            }
            return;
        }

        if (PlayMode == PlayMode.SingleLoop && SelectedMedia is not null)
        {
            // 重播当前：重新设置同一媒体（PlaybackService.Play 会重建 Media 对象）
            playbackService.Play(SelectedMedia);
            StatusText = L("StatusSingleReplay", SelectedMedia.Name);
            return;
        }

        var index = SelectedMedia is null ? -1 : playable.IndexOf(SelectedMedia);
        if (PlayMode == PlayMode.Shuffle)
        {
            PlayShuffle(playable);
            return;
        }

        var next = index + 1;
        if (next >= playable.Count)
        {
            if (PlayMode == PlayMode.ListLoop)
                _ = PlayMediaAsync(playable[0]);
            else
                StatusText = L("StatusSequentialEnd");
            return;
        }
        _ = PlayMediaAsync(playable[next]);
    }

    private void CyclePlayMode()
    {
        PlayMode = (PlayMode)(((int)PlayMode + 1) % 4);
        settingsService.PlayMode = (int)PlayMode;
        settingsService.Save();
        StatusText = L("StatusMode", PlayModeText);
    }

    private void AddToPlaylist(MediaItem? item)
    {
        if (item is null || !item.IsPlayable)
            return;
        if (PlaylistItems.Any(p => string.Equals(p.Uri, item.Uri, StringComparison.OrdinalIgnoreCase)))
        {
            StatusText = L("StatusAlreadyInList", item.Name);
            return;
        }
        PlaylistItems.Add(item);
        playlistService.Save(PlaylistItems);
        StatusText = L("StatusAddedPlaylist", item.Name);
    }

    private void RemoveFromPlaylist(MediaItem? item)
    {
        if (item is null)
            return;
        PlaylistItems.Remove(item);
        playlistService.Save(PlaylistItems);
        StatusText = L("StatusRemovedPlaylist", item.Name);
    }

    /// <summary>清空播放列表：两段式确认，第一次点击进入确认态（5 秒自动复位），第二次才清空。</summary>
    private void ClearPlaylist()
    {
        if (!IsClearConfirming)
        {
            IsClearConfirming = true;
            StatusText = L("StatusClearConfirm");
            clearConfirmTimer?.Stop();
            clearConfirmTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            clearConfirmTimer.Tick += (_, _) => ResetClearConfirm();
            clearConfirmTimer.Start();
            return;
        }

        ResetClearConfirm();
        PlaylistItems.Clear();
        playlistService.Save(PlaylistItems);
        StatusText = L("StatusPlaylistCleared");
    }

    private void ResetClearConfirm()
    {
        clearConfirmTimer?.Stop();
        clearConfirmTimer = null;
        IsClearConfirming = false;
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

    private void OpenSettings()
    {
        // 设置页要显示共享进程状态：打开前问一次端口，别显示上一次的残留值
        RefreshShareServerStatus(silent: true);
        SettingsRequested?.Invoke();
    }

    /// <summary>刷新共享进程状态文案（设置页展示）。</summary>
    private void RefreshShareServerStatus(bool silent = false)
    {
        var pong = ShareServerHost.Send("PING", 400);
        shareServerPort = 0;
        if (pong is not null && pong.StartsWith("OK", StringComparison.OrdinalIgnoreCase))
        {
            var parts = pong.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && int.TryParse(parts[1], out var port))
                shareServerPort = port;
        }
        OnPropertyChanged(nameof(ShareServerStatus));
        if (!silent)
            StatusText = ShareServerStatus;
    }

    /// <summary>结束投屏共享进程（用户手动结束的唯一入口）。正在投屏时先停投屏，避免电视端断在半路。</summary>
    private void StopShareServer()
    {
        if (IsCasting)
            StopCast(L("StatusCastStopped"));
        var ok = ShareServerHost.Stop();
        shareServerPort = 0;
        OnPropertyChanged(nameof(ShareServerStatus));
        StatusText = ok ? L("ShareServerStopOk") : L("ShareServerStopFail");
    }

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
            StatusText = L("StatusDecodeSaved");
            RefreshDecodeInfo();
            return;
        }

        // 停止当前播放并重建内核后立即恢复播放状态（VideoView 通过 PlaybackReady 重新挂载）
        var wasPlaying = SelectedMedia is not null && IsPlaying;
        var resumeMedia = SelectedMedia;
        var resumePosition = playbackService.Time;
        SaveHistoryPosition();
        playbackService.Stop();
        playbackService.Initialize(RuntimePath, mode, SelectedGpuIndex, EqEnabled, SelectedEqPresetIndex,
            VolumeNormalize, settingsService.AudioDeviceId);
        PlaybackReady?.Invoke();
        RefreshDecodeInfo();

        if (wasPlaying && resumeMedia is not null)
        {
            playbackService.Play(resumeMedia);
            // 切解码器不该丢进度：重建后回到原来的位置
            ResumeAt(resumePosition);
            StatusText = L("StatusDecodeSwitched", DecodeInfoText);
        }
        else
        {
            StatusText = L("StatusDecodeApplied", DecodeInfoText);
        }
    }

    /// <summary>保存网络设置：写入 settings.json，后续发现/浏览/投屏请求立即按新值执行。</summary>
    private void ApplyNetworkSettings()
    {
        settingsService.DiscoveryWindowSeconds = Math.Clamp(DiscoveryWindowSeconds, 2, 30);
        settingsService.CastDiscoverySeconds = Math.Clamp(CastDiscoverySeconds, 1, 15);
        settingsService.SoapTimeoutSeconds = Math.Clamp(SoapTimeoutSeconds, 3, 60);
        settingsService.BrowsePageSize = Math.Clamp(BrowsePageSize, 100, 5000);
        settingsService.Save();

        DiscoveryWindowSeconds = settingsService.DiscoveryWindowSeconds;
        CastDiscoverySeconds = settingsService.CastDiscoverySeconds;
        SoapTimeoutSeconds = settingsService.SoapTimeoutSeconds;
        BrowsePageSize = settingsService.BrowsePageSize;
        StatusText = L("StatusNetworkSaved", DiscoveryWindowSeconds, SoapTimeoutSeconds, BrowsePageSize);
    }

    /// <summary>字幕显示设置：写入设置并即时刷新画面上的字幕样式。</summary>
    private void ApplySubtitleSettings()
    {
        settingsService.SubtitleFontSize = Math.Clamp(SubtitleFontSize, 12, 48);
        settingsService.SubtitlePositionTop = SubtitlePositionTop;
        settingsService.SubtitleShowPartial = SubtitleShowPartial;
        settingsService.Save();

        SubtitleFontSize = settingsService.SubtitleFontSize;
        OnPropertyChanged(nameof(SubtitleFontSize));
        OnPropertyChanged(nameof(SubtitlePositionTop));
        StatusText = L("StatusSubtitleSaved", SubtitleFontSize,
            SubtitlePositionTop ? L("PosTop") : L("PosBottom"),
            SubtitleShowPartial ? L("PartialOn") : L("PartialOff"));
    }

    // ================= 断点续播 =================

    /// <summary>有断点就排队跳转；VLC 起播需要时间，真正的 Seek 在 ResumeTick 里做。</summary>
    private void ArmResume(MediaItem item)
    {
        resumeTimer?.Stop();
        pendingResumeSeconds = 0;
        // 换片后重置节流标记，否则新片开头若接近上一部最后位置会漏记断点
        lastHistoryRecordSeconds = -1;
        if (!settingsService.ResumePlayback || !item.IsPlayable)
            return;

        var entry = historyService.Find(item.Uri);
        if (entry is null)
            return;

        pendingResumeSeconds = entry.PositionSeconds;
        resumeAttempts = 0;
        resumeTimer?.Start();
        StatusText = L("StatusResuming", FormatTime(entry.PositionSeconds));
    }

    /// <summary>重建内核后回到原进度（切解码器、改音频设置时用）。</summary>
    private void ResumeAt(long seconds)
    {
        if (seconds <= 2)
            return;
        pendingResumeSeconds = seconds;
        resumeAttempts = 0;
        resumeTimer?.Start();
    }

    private void ResumeTick()
    {
        if (pendingResumeSeconds <= 0)
        {
            resumeTimer?.Stop();
            return;
        }

        resumeAttempts++;
        // 时长未知时先等一会儿（部分网络流要几秒才拿到长度），最多等约 8 秒
        if (LengthSeconds <= 0 && resumeAttempts < 10)
            return;

        var target = LengthSeconds > 0
            ? Math.Min(pendingResumeSeconds, Math.Max(0, LengthSeconds - 3))
            : pendingResumeSeconds;

        resumeTimer?.Stop();
        pendingResumeSeconds = 0;
        if (target <= 1)
            return;

        playbackService.Time = target;
        TimeSeconds = target;
        StatusText = L("StatusResumedTo", FormatTime(target));
        AppLog.Write($"断点续播：跳转到 {FormatTime(target)}");
    }

    /// <summary>把当前位置记入历史（停止、切集、重建内核前调用）。</summary>
    private void SaveHistoryPosition()
    {
        var item = SelectedMedia;
        if (item is null || !item.IsPlayable)
            return;
        var position = playbackService.Time;
        if (position <= 0)
            return;
        var duration = playbackService.Length > 0 ? playbackService.Length : LengthSeconds;
        historyService.Record(item.Uri, item.Name, position, duration);
        historyService.Flush();
        lastHistoryRecordSeconds = position;
    }

    /// <summary>播放中每 10 秒记一次位置，异常退出/断电也能续播。</summary>
    private void TrackHistory(long time, long length)
    {
        var item = SelectedMedia;
        if (item is null || !item.IsPlayable || time <= 0)
            return;
        if (lastHistoryRecordSeconds >= 0 && Math.Abs(time - lastHistoryRecordSeconds) < 10)
            return;
        lastHistoryRecordSeconds = time;
        historyService.Record(item.Uri, item.Name, time, length > 0 ? length : LengthSeconds);
    }

    // ================= 字幕 =================

    /// <summary>加载外挂字幕并立即切到该轨（SRT/ASS/SSA/VTT，由 VLC 自己渲染）。</summary>
    private void LoadSubtitleFile()
    {
        var path = fileDialogService.OpenSubtitleFile();
        if (string.IsNullOrWhiteSpace(path))
            return;

        if (playbackService.AddExternalSubtitle(path))
        {
            SubtitleStatus = L("StatusSubtitleLoaded", Path.GetFileName(path));
            StatusText = SubtitleStatus;
            OnPropertyChanged(nameof(SubtitleTracks));
        }
        else
        {
            StatusText = L("StatusSubtitleLoadFail");
        }
    }

    private void SetSubtitleTrack(int id)
    {
        playbackService.SetSubtitleTrack(id);
        StatusText = id < 0 ? L("StatusSubtitleTrackOff") : L("StatusSubtitleTrack", id);
    }

    /// <summary>字幕延迟微调，单位毫秒（负数表示字幕提前）。</summary>
    private void ShiftSubtitleDelay(int deltaMs)
    {
        var next = Math.Clamp(playbackService.SubtitleDelayMs + deltaMs, -30000, 30000);
        playbackService.SubtitleDelayMs = next;
        SubtitleDelayText = L("SubtitleDelayValue", next / 1000.0);
        StatusText = SubtitleDelayText;
    }

    /// <summary>加载第二条字幕：主字幕由 VLC 渲染，这条叠加在画面上，两者并存。</summary>
    private void LoadSecondarySubtitle()
    {
        var path = fileDialogService.OpenSubtitleFile();
        if (string.IsNullOrWhiteSpace(path))
            return;

        if (!secondarySubtitle.Load(path))
        {
            StatusText = L("StatusSubtitleLoadFail");
            return;
        }

        IsSecondarySubtitleOn = true;
        SecondarySubtitleInfo = L("SecondarySubtitleInfo", secondarySubtitle.FileName, secondarySubtitle.CueCount);
        SecondarySubtitleText = secondarySubtitle.TextAt(Math.Max(0, playbackService.Time)) ?? string.Empty;
        OnPropertyChanged(nameof(HasSecondarySubtitle));
        OnPropertyChanged(nameof(SecondarySubtitleName));
        StatusText = SecondarySubtitleInfo;
    }

    private void ClearSecondarySubtitle()
    {
        secondarySubtitle.Unload();
        SecondarySubtitleText = string.Empty;
        IsSecondarySubtitleOn = false;
        SecondarySubtitleInfo = string.Empty;
        OnPropertyChanged(nameof(HasSecondarySubtitle));
        OnPropertyChanged(nameof(SecondarySubtitleName));
        StatusText = L("SecondarySubtitleCleared");
    }

    private void SyncSecondarySubtitle(long seconds)
    {
        if (!IsSecondarySubtitleOn || !secondarySubtitle.IsLoaded)
            return;
        var text = secondarySubtitle.TextAt(seconds) ?? string.Empty;
        if (text != SecondarySubtitleText)
            SecondarySubtitleText = text;
    }

    // ================= 音频 =================

    /// <summary>保存并重建内核让均衡器/音量标准化生效，重建后回到原进度。</summary>
    private void ApplyAudioSettings()
    {
        settingsService.EqEnabled = EqEnabled;
        settingsService.EqPreset = Math.Clamp(SelectedEqPresetIndex, 0, EqProfiles.Count - 1);
        settingsService.VolumeNormalize = VolumeNormalize;
        settingsService.Save();

        if (!IsRuntimeReady)
        {
            StatusText = L("StatusAudioSaved");
            return;
        }

        var wasPlaying = SelectedMedia is not null && IsPlaying;
        var resumeMedia = SelectedMedia;
        var position = playbackService.Time;
        SaveHistoryPosition();
        playbackService.Stop();
        playbackService.Initialize(RuntimePath, playbackService.DecodeMode, SelectedGpuIndex,
            EqEnabled, SelectedEqPresetIndex, VolumeNormalize, settingsService.AudioDeviceId);
        PlaybackReady?.Invoke();

        if (wasPlaying && resumeMedia is not null)
        {
            playbackService.Play(resumeMedia);
            ResumeAt(position);
        }

        var presetName = EqEnabled
            ? EqPresetNames[Math.Clamp(SelectedEqPresetIndex, 0, EqPresetNames.Count - 1)]
            : L("Off");
        StatusText = L("StatusAudioApplied", presetName, VolumeNormalize ? L("On") : L("Off"));
    }

    // ================= 继续观看（右栏面板） =================

    /// <summary>切到播放列表视图；顺手收起「继续观看」，三面板互斥。</summary>
    private void ToggleQueue()
    {
        IsQueuePanelOpen = !IsQueuePanelOpen;
        if (IsQueuePanelOpen)
            IsHistoryPanelOpen = false;
    }

    /// <summary>打开/收起「继续观看」。打开时收起播放列表，三个面板互斥。</summary>
    private void ToggleHistory()
    {
        IsHistoryPanelOpen = !IsHistoryPanelOpen;
        if (!IsHistoryPanelOpen)
            return;

        IsQueuePanelOpen = false;
        RefreshHistoryItems();
    }

    /// <summary>
    /// 重建「继续观看」列表。只在打开面板、停止播放、增删清空后调用；
    /// 播放中不跟着 10 秒一次的断点写入刷新，避免列表重建把滚动位置顶掉。
    /// </summary>
    private void RefreshHistoryItems()
    {
        ContinueWatchingItems.Clear();
        foreach (var entry in historyService.Recent(20))
        {
            string meta;
            if (entry.DurationSeconds > 0)
            {
                var remaining = Math.Max(0, entry.DurationSeconds - entry.PositionSeconds);
                meta = L("HistoryMeta", entry.ProgressPercent,
                    FormatTime(entry.PositionSeconds), FormatTime(remaining));
            }
            else
            {
                meta = L("HistoryMetaUnknown", FormatTime(entry.PositionSeconds));
            }

            ContinueWatchingItems.Add(new ContinueWatchingItem(entry, meta));
        }

        IsHistoryEmpty = ContinueWatchingItems.Count == 0;
        OnPropertyChanged(nameof(HistoryCountText));
    }

    /// <summary>点击条目直接续播：走与「打开本地文件」相同的单条序列，ArmResume 会自动跳回断点。</summary>
    private async Task ResumeFromHistoryAsync(ContinueWatchingItem? item)
    {
        if (item is null)
            return;

        var entry = item.Entry;
        var isNetwork = item.IsNetworkUri;
        await PlayMediaAsync(new MediaItem
        {
            Name = entry.Name,
            Meta = L("HistoryResumeMeta", FormatTime(entry.PositionSeconds)),
            Source = isNetwork ? L("NetworkSource") : L("LocalSource"),
            Uri = entry.Uri
        }, isNetwork ? PlaybackContext.Url : PlaybackContext.Local);

        if (IsHistoryPanelOpen)
            RefreshHistoryItems();
    }

    /// <summary>× 删单条：只删断点，不删文件。</summary>
    private void RemoveHistoryEntry(ContinueWatchingItem? item)
    {
        if (item is null)
            return;

        historyService.ClearPosition(item.Entry.Uri);
        RefreshHistoryItems();
        StatusText = L("StatusHistoryRemoved", item.Name);
    }

    /// <summary>清空全部断点：沿用播放列表的两段式确认（5 秒未确认自动复位）。</summary>
    private void ClearHistory()
    {
        if (!IsHistoryClearConfirming)
        {
            IsHistoryClearConfirming = true;
            StatusText = L("StatusClearConfirm");
            historyClearTimer?.Stop();
            historyClearTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            historyClearTimer.Tick += (_, _) => ResetHistoryClearConfirm();
            historyClearTimer.Start();
            return;
        }

        ResetHistoryClearConfirm();
        historyService.Clear();
        RefreshHistoryItems();
        StatusText = L("StatusHistoryCleared");
    }

    private void ResetHistoryClearConfirm()
    {
        historyClearTimer?.Stop();
        IsHistoryClearConfirming = false;
    }

    // ================= 文件关联 / 外部打开 =================

    /// <summary>把已声明的扩展名默认程序指向本播放器（写 HKCU，随时可撤销）。</summary>
    private void SetDefaultPlayer()
    {
        try
        {
            fileAssociationService.SetDefault(true);
        }
        catch (Exception ex)
        {
            StatusText = L("StatusAssocError", ex.Message);
            return;
        }

        // 以注册表真实状态为准：Win10/11 的 effective 默认由 UserChoice/UserChoiceLatest 决定，
        // 程序既写不了也伪造不了，所以这里回显"实际生效几个格式"，并在系统页面已打开时
        // 明确告诉用户去点「设为默认值」，不做"提示成功但没生效"的假象。
        RefreshAssociationState();
        var opened = fileAssociationService.OpenedSystemSettings;
        StatusText = AssociatedExtensionCount switch
        {
            _ when opened => L("StatusAssocSystemPage", AssociatedExtensionCount, AssociationExtensionTotal),
            0 => L("StatusAssocDefaultOn"),
            var n when n >= AssociationExtensionTotal => L("StatusAssocDefaultOn"),
            var n => L("StatusAssocPartial", n, AssociationExtensionTotal)
        };
    }

    /// <summary>撤销默认：只删自己写过的值，原本指向别的播放器的扩展名保持不动。</summary>
    private void ClearDefaultPlayer()
    {
        try
        {
            fileAssociationService.SetDefault(false);
        }
        catch (Exception ex)
        {
            StatusText = L("StatusAssocError", ex.Message);
            return;
        }

        RefreshAssociationState();
        StatusText = L("StatusAssocCleared");
    }

    /// <summary>
    /// 从外部路径打开媒体（双击文件、命令行参数）。
    /// 内核还没就绪时（首次启动正在下载 libVLC）先记下来，InitializeAsync 完成后自动开播，
    /// 否则这时点开的文件会被直接丢掉。
    /// </summary>
    public async Task OpenPathAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        // 以前这里直接 return：双击一个刚被删除/已移走的文件，窗口毫无反应，
        // 用户完全不知道发生了什么（尤其从"最近使用"里点旧文件时）。
        if (IsMissingLocalFile(path))
        {
            ShowPlaybackUnavailable(Path.GetFileName(path), L("StatusFileMissing", Path.GetFileName(path)));
            return;
        }

        pendingOpenPath = path;
        if (!IsRuntimeReady)
            return;

        await PlayPendingPathAsync();
    }

    private async Task PlayPendingPathAsync()
    {
        var path = pendingOpenPath;
        if (path is null)
            return;

        pendingOpenPath = null;
        await PlayMediaAsync(new MediaItem
        {
            Name = Path.GetFileName(path),
            Meta = L("LocalFileMeta"),
            Source = L("LocalSource"),
            Uri = path
        }, PlaybackContext.Local);
    }

    private async Task DownloadSubtitleModelAsync()
    {
        if (IsBusy)
            return;
        IsBusy = true;
        try
        {
            var ok = await subtitleService.EnsureModelAsync(
                new Progress<int>(),
                new Progress<string>(msg => SubtitleStatus = msg));
            SubtitleStatus = ok ? subtitleService.ModelStatus : L("StatusModelDownloadFail");
            StatusText = SubtitleStatus;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void DeleteSubtitleModel()
    {
        subtitleService.DeleteModel();
        SubtitleStatus = subtitleService.ModelStatus;
        StatusText = SubtitleStatus;
    }

    private void RefreshDecodeInfo()
    {
        var modeLabel = SelectedDecodeMode switch
        {
            "d3d11va" => L("DecodeD3D11"),
            "dxva2" => L("DecodeDXVA2"),
            "none" => L("DecodeSoftware"),
            _ => L("AutoShort")
        };
        var gpuLabel = SelectedGpuIndex >= 0 && SelectedGpuIndex < GpuAdapters.Count
            ? GpuAdapters[SelectedGpuIndex].Name
            : L("AutoShort");
        DecodeInfoText = L("StatusDecodeInfo", modeLabel, gpuLabel);
    }

    private static string NormalizeDecodeMode(string? mode) =>
        mode?.ToLowerInvariant() is "d3d11va" or "dxva2" or "none" ? mode.ToLowerInvariant() : "auto";

    private void SetRate(float rate)
    {
        playbackService.Rate = rate;
        PlaybackRate = rate;
        StatusText = L("StatusRate", $"{rate:0.##}");
    }

    private async Task ToggleSubtitleAsync()
    {
        if (IsSubtitleOn)
        {
            subtitleService.Stop();
            IsSubtitleOn = false;
            SubtitleStatus = L("StatusSubtitleOffShort");
            StatusText = L("StatusSubtitleOff");
            return;
        }

        IsBusy = true;
        try
        {
            if (!subtitleService.IsModelReady)
            {
                SubtitleStatus = L("StatusPreparingModel");
                var ok = await subtitleService.EnsureModelAsync(
                    new Progress<int>(),
                    new Progress<string>(msg => { SubtitleStatus = msg; StatusText = msg; }));
                if (!ok)
                {
                    SubtitleStatus = L("StatusModelNotReady");
                    StatusText = SubtitleStatus;
                    return;
                }
            }

            var started = await subtitleService.StartAsync(
                new Progress<string>(msg => { SubtitleStatus = msg; StatusText = msg; }));
            IsSubtitleOn = started;
            SubtitleStatus = started ? subtitleService.ModelStatus : L("StatusStartFail");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>点投屏按钮时快速发现可投屏设备：短窗口 SSDP，合并进设备列表后返回可投屏集合。</summary>
    /// <summary>上次保存的音频输出设备（null=系统默认），供未起播时的菜单勾选状态使用。</summary>
    public string? SavedAudioDeviceId => settingsService.AudioDeviceId;

    /// <summary>
    /// 切换音频输出设备并持久化。deviceId 为空表示跟随系统默认。
    /// 选中的设备会写进 settings.json，下次启动 / 重建播放内核时按此恢复。
    /// </summary>
    public void SetAudioDevice(string? deviceId)
    {
        var normalized = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
        playbackService.SetAudioDevice(normalized);

        if (string.Equals(settingsService.AudioDeviceId, normalized, StringComparison.Ordinal))
            return;

        settingsService.AudioDeviceId = normalized;
        settingsService.Save();
    }

    public async Task<IReadOnlyList<DlanDevice>> DiscoverCastDevicesAsync()
    {
        try
        {
            var window = TimeSpan.FromSeconds(Math.Clamp(settingsService.CastDiscoverySeconds, 1, 15));
            var found = await discoveryService.DiscoverAsync(window);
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
            // 投屏快速发现也可能补进纯投屏设备，展开视图与计数要同步
            NotifyDeviceListChanged();
            return Devices.Where(d => d.CanCast).ToList();
        }
        catch
        {
            return Devices.Where(d => d.CanCast).ToList();
        }
    }

    /// <summary>接收端 AVTransport 控制端点（host + port），用于投屏前探活。</summary>
    private static (string Host, int Port)? TryDescribeEndpoint(string? controlUrl)
    {
        if (!Uri.TryCreate(controlUrl, UriKind.Absolute, out var uri))
            return null;
        return (uri.Host, uri.Port);
    }

    /// <summary>TCP 连通性探测：电视端投屏服务退出后端口会变成「积极拒绝」。</summary>
    private static async Task<bool> IsTcpReachableAsync(string host, int port, int timeoutMs = 1500)
    {
        try
        {
            using var client = new System.Net.Sockets.TcpClient();
            using var cts = new CancellationTokenSource(timeoutMs);
            await client.ConnectAsync(host, port, cts.Token);
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }

    private async Task CastToDeviceAsync(DlanDevice? device)
    {
        if (device is null || !device.CanCast)
        {
            CastStatusText = L("StatusCastUnsupported");
            StatusText = CastStatusText;
            return;
        }
        if (SelectedMedia is null || !SelectedMedia.IsPlayable)
        {
            CastStatusText = L("StatusCastNoMedia");
            StatusText = CastStatusText;
            return;
        }

        if (IsCasting)
            await StopCastAndClearAsync(L("CastSwitchCleared"));

        // 投屏前先探接收端 DMR 端口：电视上投屏应用退出/崩溃后端口会变成「积极拒绝」，
        // 此时 SetAVTransportURI 照样可能返回 200，用户却什么都看不到，只能去电视上重开。
        var receiverEndpoint = TryDescribeEndpoint(device.AvTransportControlUrl);
        if (receiverEndpoint is { } endpoint &&
            !await IsTcpReachableAsync(endpoint.Host, endpoint.Port))
        {
            var address = $"{endpoint.Host}:{endpoint.Port}";
            CastLog.Write($"投屏取消：{device.Name}({device.IpAddress}) 的投屏服务 {address} 不可达");
            CastStatusText = L("StatusCastDeviceUnreachable", device.Name, address);
            StatusText = CastStatusText;
            return;
        }

        StatusText = L("StatusCastingTo", device.Name);
        CastStatusText = StatusText;
        string? sharedUrl = null;
        string? slicePath = null;
        CastPreparedMedia? prepared = null;
        try
        {
            // 起点对齐本地当前进度；之后由用户操作（播放/暂停/拖动）指令同步，不做周期性纠偏
            var startSeconds = Math.Max(0, playbackService.Time);
            long sourceDurationSeconds = 0;
            var mediaToCast = SelectedMedia;
            if (IsLocalFile(SelectedMedia))
            {
                StatusText = L("StatusPreparingCast");
                CastStatusText = StatusText;

                // libVLC 解析可能等待数秒，放后台线程避免冻结 UI；
                // 4K 大文件 3 秒不够用（moov 十几 MB），给到 8 秒，避免时长探成 0
                var probe = await Task.Run(() => playbackService.ProbeMedia(SelectedMedia.Uri, 8000));
                sourceDurationSeconds = probe.DurationSeconds;

                // 主路径：整片投出去。电视拿到的是「完整时长的文件」，自己从头播到尾；
                // 拖进度条只是给它发一次 Seek，不再重切片——以前每 10 分钟换一段，边界必卡，
                // 拖动还会被误判成「本段播完」而接续回更早的位置，看起来像投屏断了很久。
                var repackPercent = -1;
                var repackProgress = new Progress<double>(value =>
                {
                    var percent = (int)Math.Round(value * 100);
                    if (percent <= repackPercent)
                        return;
                    repackPercent = percent;
                    CastStatusText = L("StatusCastRepackProgress", percent);
                    StatusText = CastStatusText;
                });

                try
                {
                    prepared = await mediaPrepService.PrepareWholeAsync(SelectedMedia.Uri, repackProgress);
                }
                catch (Exception ex)
                {
                    CastLog.Write($"整片准备失败（回退分段兜底）：{ex.GetType().Name}: {ex.Message}");
                }

                if (prepared is not null)
                {
                    sharedUrl = localMediaShare.ShareFile(prepared.Path, device.IpAddress);
                    if (string.IsNullOrWhiteSpace(sharedUrl))
                        throw new InvalidOperationException(L("LocalShareFail"));

                    long wholeSize = 0;
                    try { wholeSize = new FileInfo(prepared.Path).Length; } catch { }
                    mediaToCast = new MediaItem
                    {
                        Name = SelectedMedia.Name,
                        Uri = sharedUrl,
                        ObjectId = SelectedMedia.ObjectId,
                        ParentId = SelectedMedia.ParentId,
                        Source = prepared.Kind == CastPrepKind.Direct ? L("LocalShare") : L("LocalRepacked"),
                        Meta = SelectedMedia.Meta ?? string.Empty,
                        Width = probe.Width,
                        Height = probe.Height,
                        // 整片必须给完整片长：电视据此显示总时长，也才允许拖到任意位置
                        DurationSeconds = probe.DurationSeconds,
                        SizeBytes = wholeSize
                    };

                    await castService.CastAsync(device, mediaToCast, startSeconds);
                    CastLog.Write($"投屏请求已发出：{device.Name}({device.IpAddress}) url={sharedUrl} 起点={startSeconds}s " +
                                  $"整片={(prepared.Kind == CastPrepKind.Direct ? "原文件" : "重封装")} 时长={probe.DurationSeconds}s");
                }
                else
                {
                    // —— 兜底：整片直投不可用（空间不足/重封装失败）时才退回 10 分钟分段 ——
                    CastLog.Write("整片直投不可用，回退分段兜底模式");
                    var sliceMb = 0L;
                    var sliceProgress = new Progress<long>(bytes =>
                    {
                        var mb = bytes / 1024 / 1024;
                        if (mb <= sliceMb)
                            return;
                        sliceMb = mb;
                        CastStatusText = L("StatusSliceProgress", mb, CastSliceWindowSeconds / 60);
                        StatusText = CastStatusText;
                    });
                    slicePath = await mediaSliceService.SliceAsync(
                        SelectedMedia.Uri, startSeconds, CastSliceWindowSeconds, sliceProgress);

                    var shareSource = slicePath ?? SelectedMedia.Uri;
                    sharedUrl = localMediaShare.ShareFile(shareSource, device.IpAddress);
                    if (string.IsNullOrWhiteSpace(sharedUrl))
                        throw new InvalidOperationException(L("LocalShareFail"));

                    // 切片后渲染端从头播放，起点应传 0；切片失败回退时仍按本地进度 Seek
                    var castStart = slicePath is not null ? 0 : startSeconds;
                    long size = 0;
                    try { size = new FileInfo(shareSource).Length; } catch { }
                    mediaToCast = new MediaItem
                    {
                        Name = SelectedMedia.Name,
                        Uri = sharedUrl,
                        ObjectId = SelectedMedia.ObjectId,
                        ParentId = SelectedMedia.ParentId,
                        Source = slicePath is not null ? L("LocalSlice") : L("LocalShare"),
                        Meta = SelectedMedia.Meta ?? string.Empty,
                        Width = probe.Width,
                        Height = probe.Height,
                        // 切片时长兜底：ProbeMedia 对部分文件返回 0，减起点就成了负数（曾推 -54s 给电视）；
                        // 探不到时长时按本段窗口给值，上限按窗口截断。
                        DurationSeconds = slicePath is not null
                            ? (probe.DurationSeconds > startSeconds
                                ? Math.Min(probe.DurationSeconds - startSeconds, CastSliceWindowSeconds)
                                : CastSliceWindowSeconds)
                            : probe.DurationSeconds,
                        SizeBytes = size
                    };

                    await castService.CastAsync(device, mediaToCast, castStart);
                    CastLog.Write($"投屏请求已发出：{device.Name}({device.IpAddress}) url={sharedUrl} 起点={castStart}s 分段兜底");
                }
            }
            else
            {
                await castService.CastAsync(device, mediaToCast, startSeconds);
                CastLog.Write($"投屏请求已发出：{device.Name}({device.IpAddress}) url={mediaToCast.Uri} 起点={startSeconds}s 直链");
            }

            // 本机探不到时长时（部分大文件 libVLC 解析超时，实测 4.3 GB H.265 MKV 也会给 0），
            // 用接收端读到的真实时长兜底：状态栏要能显示「电视 46:41 / 2:43:08」，而不是只有半截。
            // 设备刚切媒体时会先报上一条的 URI/时长，所以多试几轮，每轮都校验 TrackURI。
            if (sourceDurationSeconds <= 0)
            {
                long? reported = null;
                for (var attempt = 1; attempt <= 3; attempt++)
                {
                    reported = await castService.GetMediaDurationSecondsAsync(device, mediaToCast.Uri, startSeconds);
                    if (reported is > 0)
                        break;
                    if (attempt < 3)
                        await Task.Delay(900);
                }

                if (reported is > 0)
                {
                    sourceDurationSeconds = reported.Value;
                    CastLog.Write($"本机未探到时长，采用接收端报告的总时长 {reported}s");
                }
                else
                {
                    CastLog.Write("本机与接收端都读不到总时长，状态栏只显示电视进度");
                }
            }

            castingDevice = device;
            castingSharedUrl = sharedUrl;
            // 只有分段兜底会有临时切片需要停投时删掉；整片用的是原文件/重封装缓存，不能删
            castingSlicePath = slicePath;
            previousMuteBeforeCast = playbackService.IsMuted;
            playbackService.IsMuted = true;
            IsLocalMuted = true;
            IsCasting = true;
            castFailureCount = 0;
            StartCastDiagnostic();

            // 记录形态供语言切换重算
            lastCastSlice = prepared is null && slicePath is not null;
            lastCastStartSeconds = startSeconds;
            lastCastShared = sharedUrl is not null;

            // 进度换算与自动接续所需的上下文
            castingSourceUri = IsLocalFile(SelectedMedia) ? SelectedMedia.Uri : null;
            // 整片直投：两边时间轴一致（偏移 0）；分段兜底：段内从 0 开始，偏移就是段起点
            castRemoteOffsetSeconds = lastCastSlice ? startSeconds : 0;
            castSegmentStartSeconds = startSeconds;
            // 0 = 整片直投，不参与自动接续；只有分段兜底才需要一个段长
            castSegmentLengthSeconds = lastCastSlice
                ? Math.Max(1, mediaToCast.DurationSeconds > 0 ? mediaToCast.DurationSeconds : CastSliceWindowSeconds)
                : 0;
            castingSourceDurationSeconds = sourceDurationSeconds;
            castingTotalSeconds = lastCastSlice ? castSegmentLengthSeconds : sourceDurationSeconds;
            castingSegmentStartedUtc = DateTime.UtcNow;
            CastRemoteProgressText = string.Empty;

            // 接收端自行播放：本机换片/停止不再结束投屏，直到用户点「停止投屏」或下一次投屏
            var prefix = lastCastSlice
                ? L("CastFromSlice", startSeconds, device.Name) + L("CastSliceWindow", CastSliceWindowSeconds / 60)
                : L("CastWholeFile", device.Name);
            CastStatusText = prefix +
                L("CastNote") +
                (sharedUrl is null ? string.Empty : L("LocalFileShared"));
            StatusText = CastStatusText;
        }
        catch (Exception ex)
        {
            // 以前这里只写状态栏，日志里什么都没有，投屏失败只能靠猜
            CastLog.Write($"投屏失败：设备={device.Name}({device.IpAddress}) 共享={sharedUrl} 切片={slicePath} 异常={ex.GetType().Name}: {ex.Message}");
            if (sharedUrl is not null)
                localMediaShare.Release(sharedUrl);
            if (slicePath is not null)
                mediaSliceService.Release(slicePath);
            castingDevice = null;
            castingSharedUrl = null;
            castingSlicePath = null;
            IsCasting = false;
            CastStatusText = L("StatusCastFail", ex.Message);
            StatusText = CastStatusText;
        }
    }

    /// <summary>
    /// 播放不可用时的统一反馈：切到播放场景并让画面中央的提示层显示具体原因。
    /// 只改状态栏是不够的——启动阶段的状态文字几秒后就会被发现流程覆盖，
    /// 用户双击一个已删除的文件时只会看到"什么都没发生"。
    /// </summary>
    private void ShowPlaybackUnavailable(string? name, string reason)
    {
        PlayingName = string.IsNullOrWhiteSpace(name) ? PlayingName : name;
        PlayingMeta = reason;
        IsPlaybackUnavailable = true;
        StatusText = reason;
        if (Scene != AppScene.Playing && Scene != AppScene.Fullscreen)
        {
            SelectedMedia = null;
            SetScene(AppScene.Playing);
        }
    }

    /// <summary>本地路径（不含协议）且文件已不存在：这种"死条目"开播只会静默失败。</summary>
    private static bool IsMissingLocalFile(string? uri)
    {
        if (string.IsNullOrWhiteSpace(uri) || uri.Contains("://", StringComparison.Ordinal))
            return false;
        try
        {
            return !File.Exists(uri);
        }
        catch
        {
            // 路径过长/含非法字符：交给播放器自己报错，别在这里误判
            return false;
        }
    }

    private static bool IsLocalFile(MediaItem item)    {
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
                RunOnUi(() => StopCast(L("CastActionFailStop", actionName, ex.Message)));
                castFailureCount = 0;
            }
            else
            {
                RunOnUi(() => { CastStatusText = L("StatusCastActionFail", actionName, castFailureCount); });
            }
        }
    }

    /// <summary>
    /// 只读诊断巡检：每 15 秒读一次接收端真实进度并写入 cast.log，
    /// 用于排查「接收端自行停止」。只读、不 Seek、不停播、不改任何投屏状态。
    /// </summary>
    private void StartCastDiagnostic()
    {
        castDiagCts?.Cancel();
        castDiagCts?.Dispose();
        castDiagCts = new CancellationTokenSource();
        _ = Task.Run(() => CastDiagnosticLoopAsync(castDiagCts.Token));
    }

    private async Task CastDiagnosticLoopAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(15), token);
                var device = castingDevice;
                if (device is null || !IsCasting)
                    break;

                // try 必须留在循环体内部：GetPositionSecondsAsync 超时会抛 TimeoutException，
                // 若让它穿出循环，一次超时就会永久结束整条巡检线程，之后 cast.log 再无记录。
                try
                {
                    var remote = await castService.GetPositionSecondsAsync(device, token);
                    var state = await castService.GetTransportStateAsync(device, token);
                    var local = Math.Max(0, playbackService.Time);
                    // 接收端时间轴换算到本机时间轴：整片直投偏移为 0，分段兜底要加段起点
                    var remoteAbsolute = remote + castRemoteOffsetSeconds;
                    if (remote is null)
                        CastLog.Write($"巡检：{device.Name} 进度读取失败/不支持（本机 {local}s）— 接收端可能已停止或设备不支持 GetPositionInfo");
                    else
                        CastLog.Write($"巡检：{device.Name} 接收端 {remoteAbsolute}s（原始 {remote}s）/ 本机 {local}s / 差 {local - remoteAbsolute}s / 状态 {state ?? "未知"}");

                    UpdateCastRemoteProgress(remoteAbsolute);

                    // 自动接续：只服务分段兜底模式（整片直投时 castSegmentLengthSeconds = 0，不会触发）
                    await TryAutoContinueAsync(device, remote, state, token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    var local = Math.Max(0, playbackService.Time);
                    CastLog.Write($"巡检：{device.Name} 读取异常（本机 {local}s，下一轮重试）：{ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            CastLog.Write($"巡检异常（不影响投屏）：{ex.Message}");
        }
    }

    /// <summary>状态栏右侧显示电视端真实进度：「电视 34:31 / 2:02:21」。整片投屏下这就是片子进度。</summary>
    private void UpdateCastRemoteProgress(long? remoteAbsolute)
    {
        if (!IsCasting || remoteAbsolute is null)
            return;
        var text = castingTotalSeconds > 0
            ? L("CastRemoteTime", FormatClock(remoteAbsolute.Value), FormatClock(castingTotalSeconds))
            : L("CastRemoteTimeOnly", FormatClock(remoteAbsolute.Value));
        RunOnUi(() => CastRemoteProgressText = text);
    }

    /// <summary>超过 1 小时的时长用 H:MM:SS，否则 MM:SS（整片 2 小时片不能显示成 122:21）。</summary>
    private static string FormatClock(long seconds)
    {
        if (seconds < 0)
            seconds = 0;
        return seconds >= 3600
            ? $"{seconds / 3600}:{seconds % 3600 / 60:00}:{seconds % 60:00}"
            : $"{seconds / 60:00}:{seconds % 60:00}";
    }

    /// <summary>
    /// 本段播完就自动切下一段继续投（仅分段兜底模式）。
    /// 判据必须严格：只有「进度确实到段尾」或「设备报 STOPPED 且进度已在段尾附近」才续；
    /// 以前只要读到 0s/STOPPED 就续，用户一拖进度条（电视 Seek 不生效、位置归零）就被当成播完，
    /// 续到了更早的位置，表现成「投屏断了、很久才恢复」。
    /// </summary>
    private async Task TryAutoContinueAsync(
        DlanDevice device, long? remoteSeconds, string? transportState, CancellationToken token)
    {
        if (!IsCasting || autoContinueRunning)
            return;
        if (castingSlicePath is null || castingSourceUri is null || castSegmentLengthSeconds <= 0)
            return;
        if (DateTime.UtcNow - castingSegmentStartedUtc < TimeSpan.FromSeconds(8))
            return;
        // 用户刚拖过进度：20 秒内一律不判播完，给接收端缓冲和定位的时间
        if (lastManualSeekUtc != default && DateTime.UtcNow - lastManualSeekUtc < TimeSpan.FromSeconds(20))
            return;
        if (!ReferenceEquals(castingDevice, device))
            return;

        var state = transportState?.Trim().ToUpperInvariant();
        var stopped = state is "STOPPED" or "NO_MEDIA_PRESENT";
        var nearEnd = remoteSeconds is { } pos && pos >= Math.Max(1, castSegmentLengthSeconds - 2);
        if (!nearEnd && !(stopped && remoteSeconds is null))
        {
            if (stopped)
                CastLog.Write($"自动接续跳过：接收端已停止但进度只有 {remoteSeconds?.ToString() ?? "未知"}s（段长 {castSegmentLengthSeconds}s），不当作播完");
            return;
        }

        autoContinueRunning = true;
        try
        {
            await ContinueCastAsync(device, token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            CastLog.Write($"自动接续失败：{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            autoContinueRunning = false;
        }
    }

    /// <summary>切下一段并接着投；已到片尾则结束投屏。</summary>
    private async Task ContinueCastAsync(DlanDevice device, CancellationToken token)
    {
        var nextStart = castSegmentStartSeconds + castSegmentLengthSeconds;
        if (castingSourceDurationSeconds > 0 && nextStart >= castingSourceDurationSeconds - 2)
        {
            CastLog.Write($"自动接续：已到片尾（{nextStart}s / {castingSourceDurationSeconds}s），结束投屏");
            await StopCastAndClearAsync(L("CastEndedAtEnd"));
            return;
        }

        var sourceUri = castingSourceUri!;
        CastLog.Write($"自动接续：本段播完，准备从 {nextStart}s 切下一段");
        CastStatusText = L("StatusAutoContinuePreparing", nextStart);
        StatusText = CastStatusText;

        var sliceMb = 0L;
        var progress = new Progress<long>(bytes =>
        {
            var mb = bytes / 1024 / 1024;
            if (mb <= sliceMb)
                return;
            sliceMb = mb;
            CastStatusText = L("StatusSliceProgress", mb, CastSliceWindowSeconds / 60);
            StatusText = CastStatusText;
        });

        var slicePath = await mediaSliceService.SliceAsync(
            sourceUri, nextStart, CastSliceWindowSeconds, progress, token);
        if (slicePath is null)
        {
            CastLog.Write("自动接续：切片失败（已回退为不接续），投屏停在本段末尾");
            CastStatusText = L("StatusAutoContinueFailed");
            StatusText = CastStatusText;
            return;
        }

        var sharedUrl = localMediaShare.ShareFile(slicePath, device.IpAddress);
        if (string.IsNullOrWhiteSpace(sharedUrl))
        {
            CastLog.Write("自动接续：本地共享失败");
            mediaSliceService.Release(slicePath);
            CastStatusText = L("StatusAutoContinueFailed");
            StatusText = CastStatusText;
            return;
        }

        long size = 0;
        try { size = new FileInfo(slicePath).Length; } catch { }
        var item = new MediaItem
        {
            Name = SelectedMedia?.Name ?? Path.GetFileName(sourceUri),
            Uri = sharedUrl,
            ObjectId = SelectedMedia?.ObjectId ?? "0",
            ParentId = SelectedMedia?.ParentId ?? "0",
            Source = L("LocalSlice"),
            Meta = SelectedMedia?.Meta ?? string.Empty,
            DurationSeconds = CastSliceWindowSeconds,
            SizeBytes = size
        };

        // 先投新的，成功后再释放上一段的切片与共享
        await castService.CastAsync(device, item, 0);

        var oldSlice = castingSlicePath;
        var oldUrl = castingSharedUrl;
        castingSlicePath = slicePath;
        castingSharedUrl = sharedUrl;
        if (!string.IsNullOrEmpty(oldUrl))
            localMediaShare.Release(oldUrl);
        if (!string.IsNullOrEmpty(oldSlice))
            mediaSliceService.Release(oldSlice);

        castSegmentStartSeconds = nextStart;
        castSegmentLengthSeconds = CastSliceWindowSeconds;
        castRemoteOffsetSeconds = nextStart;
        castingTotalSeconds = CastSliceWindowSeconds;
        CastRemoteProgressText = string.Empty;
        lastCastStartSeconds = nextStart;
        lastCastSlice = true;
        lastCastShared = true;
        castingSegmentStartedUtc = DateTime.UtcNow;

        CastLog.Write($"自动接续完成：{device.Name}({device.IpAddress}) 起点={nextStart}s 切片={Path.GetFileName(slicePath)}");
        CastStatusText = L("CastAutoContinued", nextStart, device.Name) + L("CastNote") + L("LocalFileShared");
        StatusText = CastStatusText;
    }

    /// <summary>用户点「停止投屏」：立即更新本机状态，接收端清空在后台执行。</summary>
    private void StopCast(string? message = null)
    {
        var clearTask = StopCastCore(message);
        if (clearTask is not null)
            _ = clearTask;
    }

    /// <summary>
    /// 下一次投屏前的停止：等待接收端清空完成后再返回，
    /// 避免 ClearQueue / 空 URI 与新投屏的 SetAVTransportURI 竞态。
    /// </summary>
    private async Task StopCastAndClearAsync(string? message = null)
    {
        var clearTask = StopCastCore(message);
        if (clearTask is not null)
            await clearTask;
    }

    /// <summary>停止投屏的公共状态处理；返回需要后台执行的接收端清空任务。</summary>
    private Task? StopCastCore(string? message = null)
    {
        CastLog.Write($"投屏结束：{message ?? "用户停止"}");
        castDiagCts?.Cancel();
        castDiagCts?.Dispose();
        castDiagCts = null;
        var device = castingDevice;
        castingDevice = null;
        var sharedUrl = castingSharedUrl;
        castingSharedUrl = null;
        var slicePath = castingSlicePath;
        castingSlicePath = null;

        // 本机状态立即恢复
        playbackService.IsMuted = previousMuteBeforeCast;
        IsLocalMuted = previousMuteBeforeCast;
        IsCasting = false;
        castRemoteOffsetSeconds = 0;
        castingTotalSeconds = 0;
        castSegmentLengthSeconds = 0;
        lastManualSeekUtc = default;
        CastRemoteProgressText = string.Empty;
        // 停播提示只放 StatusText 一处，CastStatusText 留空，否则状态栏会出现「已停止投屏 · 已停止投屏」
        StatusText = message ?? L("StatusCastStopped");
        CastStatusText = string.Empty;

        if (device is null)
        {
            if (sharedUrl is not null)
                localMediaShare.Release(sharedUrl);
            if (slicePath is not null)
                mediaSliceService.Release(slicePath);
            return null;
        }

        return Task.Run(() => ClearReceiverAsync(device, sharedUrl, slicePath));
    }

    /// <summary>清空接收端当前媒体（Stop + ClearQueue + 空 URI），最后释放本地分享 URL。</summary>
    private async Task ClearReceiverAsync(DlanDevice device, string? sharedUrl, string? slicePath = null)
    {
        try
        {
            await castService.StopAndClearAsync(device);
        }
        catch (Exception ex)
        {
            CastLog.Write($"清空接收端失败：{ex.Message}");
        }
        finally
        {
            if (sharedUrl is not null)
                localMediaShare.Release(sharedUrl);
            if (slicePath is not null)
                mediaSliceService.Release(slicePath);
        }
    }

    private void ToggleLocalMute()
    {
        playbackService.IsMuted = !playbackService.IsMuted;
        IsLocalMuted = playbackService.IsMuted;
        CastStatusText = IsLocalMuted ? L("StatusLocalMutedCast") : L("StatusLocalSoundCast");
        StatusText = CastStatusText;
    }

    private void ClearCache()
    {
        var freed = cacheService.ClearCache();
        RefreshCacheSize();
        StatusText = L("StatusCacheCleared", freed / 1024 / 1024);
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
            AppScene.Download => L("FirstUse"),
            AppScene.Welcome => L("WelcomeUse"),
            AppScene.Fullscreen => string.IsNullOrWhiteSpace(PlayingName) ? L("FullscreenScene") : $"· {PlayingName}",
            AppScene.Browse => string.IsNullOrWhiteSpace(SharePathText) ? L("ShareScene") : $"· {SharePathText}",
            _ => string.IsNullOrWhiteSpace(PlayingName) ? L("PlayingScene") : $"· {PlayingName}"
        };
    }
}
