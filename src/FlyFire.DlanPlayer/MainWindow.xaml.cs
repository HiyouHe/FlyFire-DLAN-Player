using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FlyFire.DlanPlayer.Models;
using FlyFire.DlanPlayer.ViewModels;

namespace FlyFire.DlanPlayer;

public partial class MainWindow : Window
{
    private MainViewModel? viewModel;
    private bool seeking;
    private WindowState previousWindowState = WindowState.Normal;
    private Rect previousWindowRect;
    private bool previousTopmost;
    private bool isTrueFullscreen;
    private double pendingSeekSeconds = -1;

    // 无边框窗口最大化时默认铺满整屏（含任务栏），需拦截 WM_GETMINMAXINFO 把最大化范围限制在工作区
    private const int WM_GETMINMAXINFO = 0x0024;

    // VideoView 的 HwndHost 是原生 "static" 子窗口，没有 CS_DBLCLKS 样式：
    // 系统不会为它合成 WM_LBUTTONDBLCLK，所以只能监听 WM_LBUTTONDOWN 自行判定双击。
    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONDOWN = 0x0201;

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    private LowLevelMouseProc? mouseHookProc;
    private IntPtr mouseHookHandle = IntPtr.Zero;
    private IntPtr mainWindowHandle = IntPtr.Zero;
    private DateTime lastVideoDoubleClick = DateTime.MinValue;
    private DateTime lastMouseDownTime = DateTime.MinValue;
    private int lastMouseDownX;
    private int lastMouseDownY;
    private const int DoubleClickIntervalMs = 400;
    private const int DoubleClickDistancePx = 10;

    // 单击播放/暂停：延迟略大于双击窗口，双击时取消、无第二击则执行暂停/继续
    private DispatcherTimer? singleClickTimer;
    private const int SingleClickDelayMs = 450;

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseHookPoint { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public MouseHookPoint Pt;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point point);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
        public Point(int x, int y) { X = x; Y = y; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point Reserved;
        public Point MaxSize;
        public Point MaxPosition;
        public Point MinTrackSize;
        public Point MaxTrackSize;
    }

    public MainWindow()
    {
        InitializeComponent();

        SourceInitialized += MainWindow_SourceInitialized;

        var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        var iconPath = Path.Combine(assets, "Logo.ico");
        if (File.Exists(iconPath))
        {
            // 取 ICO 中最大帧（256x256），避免 BitmapImage 默认取 16x16 导致任务栏图标模糊
            var iconDecoder = new IconBitmapDecoder(
                new Uri(iconPath), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var iconFrame = iconDecoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
            if (iconFrame is not null)
                Icon = iconFrame;
        }

        var logoPath = Path.Combine(assets, "Logo.png");
        if (File.Exists(logoPath))
            TitleLogo.Source = new BitmapImage(new Uri(logoPath));

        Loaded += MainWindow_Loaded;
        DataContextChanged += MainWindow_DataContextChanged;
        Closed += MainWindow_Closed;

        singleClickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(SingleClickDelayMs) };
        singleClickTimer.Tick += (_, _) =>
        {
            singleClickTimer.Stop();
            if (viewModel?.Scene is AppScene.Playing or AppScene.Fullscreen)
                viewModel.PlayPauseCommand.Execute(null);
        };

        // 全局鼠标钩子不依赖 HwndHost 的句柄创建时机，双击视频最可靠
        mouseHookProc = MouseHookCallback;
        var moduleName = Process.GetCurrentProcess().MainModule?.ModuleName;
        mouseHookHandle = SetWindowsHookEx(WH_MOUSE_LL, mouseHookProc, GetModuleHandle(moduleName), 0);
        LogDoubleClick($"钩子安装 handle={mouseHookHandle} err={Marshal.GetLastWin32Error()} module={moduleName}");
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        mainWindowHandle = new WindowInteropHelper(this).Handle;
        if (PresentationSource.FromVisual(this) is HwndSource source)
            source.AddHook(WndProc);
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        if (mouseHookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(mouseHookHandle);
            mouseHookHandle = IntPtr.Zero;
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam.ToInt32() == WM_LBUTTONDOWN)
        {
            try
            {
                var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                var now = DateTime.UtcNow;

                // 诊断：确认每次点击究竟命中哪个窗口（static 视频子窗口 / 命中层 / 主窗口）
                var hitWnd = WindowFromPoint(new Point(data.Pt.X, data.Pt.Y));
                var cls = new StringBuilder(256);
                GetClassName(hitWnd, cls, cls.Capacity);
                GetWindowThreadProcessId(hitWnd, out var hitPid);
                var selfPid = (uint)Environment.ProcessId;

                var local = PointFromScreen(new System.Windows.Point(data.Pt.X, data.Pt.Y));
                var center = CenterArea.TransformToAncestor(this)
                    .TransformBounds(new Rect(0, 0, CenterArea.ActualWidth, CenterArea.ActualHeight));
                var hitArea = center.Contains(local);
                var foreground = GetForegroundWindow();

                var isDouble =
                    (now - lastMouseDownTime).TotalMilliseconds <= DoubleClickIntervalMs &&
                    Math.Abs(data.Pt.X - lastMouseDownX) <= DoubleClickDistancePx &&
                    Math.Abs(data.Pt.Y - lastMouseDownY) <= DoubleClickDistancePx;
                lastMouseDownTime = now;
                lastMouseDownX = data.Pt.X;
                lastMouseDownY = data.Pt.Y;

                if (viewModel?.Scene is AppScene.Playing or AppScene.Fullscreen)
                {
                    LogDoubleClick($"DOWN scene={viewModel.Scene} at={data.Pt.X},{data.Pt.Y} hitArea={hitArea} " +
                                   $"wnd={hitWnd} cls={cls} pid={hitPid} self={hitPid == selfPid} " +
                                   $"fg={foreground} main={mainWindowHandle} dbl={isDouble}");

                    // 命中窗口属于本进程即可：static 子窗口点击时无法依赖 GetForegroundWindow
                    // 一定等于主窗口句柄，用进程归属判定更稳。
                    if (hitArea && mainWindowHandle != IntPtr.Zero && hitPid == selfPid)
                    {
                        if (isDouble)
                        {
                            // 双击：取消待执行的单击，切换全屏
                            singleClickTimer?.Stop();
                            ToggleFromVideoDoubleClick();
                        }
                        else
                        {
                            // 单击：延迟执行播放/暂停；若随后判定为双击会被上面取消
                            singleClickTimer?.Stop();
                            singleClickTimer?.Start();
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                LogDoubleClick($"HOOK-ERROR {ex.GetType().Name}: {ex.Message}");
            }
        }

        return CallNextHookEx(mouseHookHandle, nCode, wParam, lParam);
    }

    private static void LogDoubleClick(string message)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FlyFire DLAN Player", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "doubleclick.log"),
                $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
        }
        catch
        {
            // 日志失败不影响播放
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // 普通最大化限制在工作区避开任务栏；真全屏时不限制，让画面覆盖任务栏。
        if (msg == WM_GETMINMAXINFO && !isTrueFullscreen)
        {
            var workArea = SystemParameters.WorkArea; // 不含任务栏的工作区（DIP）
            var dpi = VisualTreeHelper.GetDpi(this);
            var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            info.MaxPosition.X = (int)Math.Round(workArea.Left * dpi.DpiScaleX);
            info.MaxPosition.Y = (int)Math.Round(workArea.Top * dpi.DpiScaleY);
            info.MaxSize.X = (int)Math.Round(workArea.Width * dpi.DpiScaleX);
            info.MaxSize.Y = (int)Math.Round(workArea.Height * dpi.DpiScaleY);
            Marshal.StructureToPtr(info, lParam, false);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var welcomePath = Path.Combine(AppContext.BaseDirectory, "Welcome.htm");
        if (File.Exists(welcomePath))
            WelcomeBrowser.Navigate(new Uri(welcomePath));

        viewModel?.InitializeCommand.Execute(null);
    }

    private void MainWindow_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not MainViewModel vm)
            return;

        if (viewModel is not null)
            viewModel.PropertyChanged -= ViewModel_PropertyChanged;

        viewModel = vm;
        viewModel.PropertyChanged += ViewModel_PropertyChanged;
        viewModel.PlaybackReady += UpdateVideoViews;
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsFullscreen))
        {
            var fullscreen = viewModel?.IsFullscreen == true;
            // 全屏时收起左右栏，让中间唯一的 VideoView 铺满窗口；退出后恢复 240 宽度
            LeftColumn.Width = new GridLength(fullscreen ? 0 : 240);
            RightColumn.Width = new GridLength(fullscreen ? 0 : 240);

            if (fullscreen)
            {
                previousWindowState = WindowState;
                previousWindowRect = new Rect(Left, Top, Width, Height);
                previousTopmost = Topmost;
                isTrueFullscreen = true;

                // 不用 Maximized（仍会被 Windows 限制在工作区），直接按整屏尺寸定位
                WindowState = WindowState.Normal;
                Left = SystemParameters.VirtualScreenLeft;
                Top = SystemParameters.VirtualScreenTop;
                Width = SystemParameters.VirtualScreenWidth;
                Height = SystemParameters.VirtualScreenHeight;
                Topmost = true; // 覆盖其他悬浮窗
            }
            else
            {
                WindowState = WindowState.Normal;
                Left = previousWindowRect.Left;
                Top = previousWindowRect.Top;
                Width = previousWindowRect.Width;
                Height = previousWindowRect.Height;
                WindowState = previousWindowState;
                Topmost = previousTopmost;
                isTrueFullscreen = false;
            }

            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(UpdateVideoViews));
        }

        if (e.PropertyName == nameof(MainViewModel.Scene))
            UpdateVideoViews();
    }

    private void UpdateVideoViews()
    {
        if (viewModel is null)
            return;

        var mediaPlayer = viewModel.PlaybackService.MediaPlayer;
        var shouldShowVideo = viewModel.Scene is AppScene.Playing or AppScene.Fullscreen;
        var target = shouldShowVideo ? mediaPlayer : null;
        if (VideoView.MediaPlayer != target)
            VideoView.MediaPlayer = target;
    }

    /// <summary>鼠标钩子与 WPF 事件可能同时命中，用时间窗去重避免切换两次。</summary>
    private void ToggleFromVideoDoubleClick()
    {
        var now = DateTime.UtcNow;
        if ((now - lastVideoDoubleClick).TotalMilliseconds < 300)
            return;
        lastVideoDoubleClick = now;
        LogDoubleClick("触发全屏切换");
        viewModel?.ToggleFullscreenCommand.Execute(null);
    }

    private void VideoHitArea_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2)
            return;
        LogDoubleClick("透明命中层收到双击");
        ToggleFromVideoDoubleClick();
    }

    private void CenterArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2)
            return;
        // 双击按钮/滑块等交互控件时不触发全屏
        if (e.OriginalSource is Button or Slider or TextBox or MenuItem)
            return;
        ToggleFromVideoDoubleClick();
    }

    private void AudioButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || viewModel is null)
            return;

        AudioMenu.Items.Clear();
        var current = viewModel.PlaybackService.CurrentAudioDeviceId;

        var defaultItem = new MenuItem
        {
            Header = "系统默认",
            IsCheckable = true,
            IsChecked = string.IsNullOrWhiteSpace(current),
            Foreground = new SolidColorBrush(Color.FromRgb(200, 200, 200))
        };
        defaultItem.Click += (_, _) =>
        {
            viewModel.PlaybackService.SetAudioDevice(null);
            StatusHint("音频输出已切换为系统默认");
        };
        AudioMenu.Items.Add(defaultItem);

        var devices = viewModel.PlaybackService.GetAudioDevices();
        if (devices.Count == 0)
        {
            AudioMenu.Items.Add(new MenuItem
            {
                Header = "未枚举到可选设备（使用系统默认）",
                IsEnabled = false,
                Foreground = new SolidColorBrush(Color.FromRgb(154, 154, 154))
            });
        }
        else
        {
            foreach (var device in devices)
            {
                var item = new MenuItem
                {
                    Header = device.DisplayName,
                    Tag = device.DeviceIdentifier,
                    IsCheckable = true,
                    IsChecked = string.Equals(current, device.DeviceIdentifier, StringComparison.Ordinal)
                };
                item.Click += (_, _) =>
                {
                    viewModel.PlaybackService.SetAudioDevice(device.DeviceIdentifier);
                    StatusHint($"音频输出：{device.DisplayName}");
                };
                AudioMenu.Items.Add(item);
            }
        }

        AudioMenu.PlacementTarget = btn;
        AudioMenu.IsOpen = true;
    }

    private void StatusHint(string text)
    {
        if (viewModel is not null)
            viewModel.StatusText = text;
    }

    private void RateButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.ContextMenu is not null)
        {
            btn.ContextMenu.PlacementTarget = btn;
            btn.ContextMenu.IsOpen = true;
        }
    }

    private void RateItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item && float.TryParse(item.Tag?.ToString(), out var rate))
            viewModel?.SetRateCommand.Execute(rate);
    }

    private async void CastButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || viewModel is null)
            return;
        // 双保险：本机无可播内容且未投屏时不允许打开投屏菜单
        if (!viewModel.CanCast)
            return;

        void RebuildMenu(IReadOnlyList<DlanDevice>? devices = null)
        {
            CastMenu.Items.Clear();
            // 投屏中：菜单首项「停止投屏」；点设备（含当前设备）则用本机当前媒体重新投屏
            if (viewModel.IsCasting)
            {
                var stopItem = new MenuItem { Header = "停止投屏（恢复本地声音）" };
                stopItem.Click += (_, _) => viewModel.StopCastCommand.Execute(null);
                CastMenu.Items.Add(stopItem);
                CastMenu.Items.Add(new Separator());
            }
            if (devices is null)
            {
                CastMenu.Items.Add(new MenuItem
                {
                    Header = "正在发现可投屏设备…",
                    IsEnabled = false,
                    Foreground = new SolidColorBrush(Color.FromRgb(154, 154, 154))
                });
            }
            else if (devices.Count == 0)
            {
                CastMenu.Items.Add(new MenuItem
                {
                    Header = "未发现支持投屏的设备",
                    IsEnabled = false,
                    Foreground = new SolidColorBrush(Color.FromRgb(154, 154, 154))
                });
            }
            else
            {
                foreach (var device in devices)
                {
                    var isCurrent = viewModel.IsCasting &&
                        string.Equals(device.Usn, viewModel.CastingDeviceUsn, StringComparison.OrdinalIgnoreCase);
                    var header = $"{device.Name} ({device.IpAddress})" +
                        (isCurrent ? " · 投屏中（点击用当前内容重新投屏）" : string.Empty);
                    var item = new MenuItem { Header = header, Tag = device };
                    item.Click += (_, _) => viewModel.CastToDeviceCommand.Execute(device);
                    CastMenu.Items.Add(item);
                }
            }
        }

        // 先给出占位提示，再做一次短窗口 SSDP 快速发现（约 3 秒），不阻塞 UI
        RebuildMenu();
        CastMenu.PlacementTarget = btn;
        CastMenu.IsOpen = true;

        var targets = await viewModel.DiscoverCastDevicesAsync();
        RebuildMenu(targets);
    }

    private void MainWindow_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && viewModel?.IsFullscreen == true)
        {
            viewModel.ToggleFullscreenCommand.Execute(null);
            e.Handled = true;
            return;
        }

        // 空格键播放 / 暂停：仅在播放或全屏场景生效，且焦点不在文本输入控件上
        if (e.Key == Key.Space && viewModel?.Scene is AppScene.Playing or AppScene.Fullscreen &&
            e.OriginalSource is not TextBox and not Button and not CheckBox and not ComboBox)
        {
            viewModel.PlayPauseCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void SeekSlider_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        seeking = true;
        pendingSeekSeconds = -1;
        if (viewModel is not null)
            viewModel.IsSeeking = true;
    }

    private void SeekSlider_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        seeking = false;
        if (viewModel is not null)
        {
            viewModel.IsSeeking = false;
            if (pendingSeekSeconds >= 0)
                viewModel.SeekCommand.Execute(pendingSeekSeconds);
        }
        pendingSeekSeconds = -1;
    }

    private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // 拖动过程中只记录目标位置，松开后只 Seek 一次，避免频繁 Seek 与回调重入导致崩溃
        if (!seeking || double.IsNaN(SeekSlider.Value) || double.IsInfinity(SeekSlider.Value))
            return;
        var max = Math.Max(0, SeekSlider.Maximum);
        pendingSeekSeconds = Math.Clamp(SeekSlider.Value, 0, max);
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (viewModel is null)
            return;

        var value = (int)Math.Round(VolumeSlider.Value);
        if (value != viewModel.Volume)
            viewModel.VolumeCommand.Execute((double)value);
    }

    // 自绘标题栏拖动：只响应在标题栏空白处按下，按钮点击不触发拖动
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && e.OriginalSource is not Button)
        {
            Maximize_Click(sender, e);
            return;
        }

        if (e.ButtonState != MouseButtonState.Pressed || WindowState == WindowState.Maximized)
            return;

        if (e.OriginalSource is Button)
            return;

        DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
