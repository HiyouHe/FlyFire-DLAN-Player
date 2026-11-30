using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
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
    private bool previousTopmost;
    private bool isTrueFullscreen;

    // 无边框窗口最大化时默认铺满整屏（含任务栏），需拦截 WM_GETMINMAXINFO 把最大化范围限制在工作区
    private const int WM_GETMINMAXINFO = 0x0024;

    // VideoView 的 HwndHost 是原生子窗口，会吞掉 WPF 的鼠标事件；
    // 需要子类化该子窗口才能收到双击视频画面的消息。
    private const int GWLP_WNDPROC = -4;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONDBLCLK = 0x0203;

    private delegate IntPtr VideoWndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private VideoWndProcDelegate? videoWndProc;
    private IntPtr hookedVideoHandle = IntPtr.Zero;
    private IntPtr previousVideoProcPtr = IntPtr.Zero;
    private DateTime lastVideoDoubleClick = DateTime.MinValue;
    private DateTime lastVideoClick = DateTime.MinValue;
    private int lastVideoClickX;
    private int lastVideoClickY;

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "CallWindowProcW")]
    private static extern IntPtr CallWindowProc(IntPtr prev, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static IntPtr SetWindowProc(IntPtr hWnd, IntPtr newProc) => IntPtr.Size == 8
        ? SetWindowLongPtr(hWnd, GWLP_WNDPROC, newProc)
        : new IntPtr(SetWindowLong(hWnd, GWLP_WNDPROC, newProc.ToInt32()));

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X; public int Y; }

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
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        if (PresentationSource.FromVisual(this) is HwndSource source)
            source.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // 兜底：WS_EX_TRANSPARENT 的 HwndHost 可能把鼠标消息交给父窗口，
        // 此时在主窗口按坐标判定双击是否落在播放区。
        if (msg == WM_LBUTTONDBLCLK && viewModel?.Scene is AppScene.Playing or AppScene.Fullscreen)
        {
            var bits = lParam.ToInt64();
            var point = new System.Windows.Point(
                unchecked((short)(bits & 0xFFFF)), unchecked((short)((bits >> 16) & 0xFFFF)));
            var center = CenterArea.TransformToAncestor(this)
                .TransformBounds(new Rect(0, 0, CenterArea.ActualWidth, CenterArea.ActualHeight));
            if (center.Contains(point))
            {
                ToggleFromVideoDoubleClick();
                handled = true;
                return IntPtr.Zero;
            }
        }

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
                previousTopmost = Topmost;
                isTrueFullscreen = true;
                Topmost = true; // 覆盖其他悬浮窗
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowState = previousWindowState == WindowState.Maximized ? WindowState.Normal : previousWindowState;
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

        if (shouldShowVideo && mediaPlayer is not null)
            HookVideoViewDoubleClick();
    }

    /// <summary>子类化 VideoView 的原生子窗口，捕获双击画面以切换全屏。</summary>
    private void HookVideoViewDoubleClick()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            IntPtr hwnd;
            try
            {
                var host = VideoView.Template?.FindName("PART_PlayerHost", VideoView) as HwndHost;
                hwnd = host?.Handle ?? IntPtr.Zero;
            }
            catch
            {
                return; // HwndHost 尚未创建
            }

            if (hwnd == IntPtr.Zero || hwnd == hookedVideoHandle)
                return;

            if (hookedVideoHandle != IntPtr.Zero && previousVideoProcPtr != IntPtr.Zero)
                SetWindowProc(hookedVideoHandle, previousVideoProcPtr);

            hookedVideoHandle = hwnd;
            videoWndProc = VideoHwndProc; // 保持委托存活，避免被 GC 回收后回调崩溃
            previousVideoProcPtr = SetWindowProc(hwnd, Marshal.GetFunctionPointerForDelegate(videoWndProc));
        });
    }

    private IntPtr VideoHwndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        // "static" 子窗口不一定带 CS_DBLCLKS，未必产生 DBLCLK 消息：
        // 自己按双击时间/距离阈值判定，保证双击画面一定能触发全屏。
        if (msg == WM_LBUTTONDOWN)
        {
            var bits = lParam.ToInt64();
            var x = unchecked((short)(bits & 0xFFFF));
            var y = unchecked((short)((bits >> 16) & 0xFFFF));
            var now = DateTime.UtcNow;
            if ((now - lastVideoClick).TotalMilliseconds <= 400 &&
                Math.Abs(x - lastVideoClickX) <= 6 && Math.Abs(y - lastVideoClickY) <= 6)
            {
                lastVideoClick = DateTime.MinValue;
                ToggleFromVideoDoubleClick();
                return IntPtr.Zero;
            }
            lastVideoClick = now;
            lastVideoClickX = x;
            lastVideoClickY = y;
        }

        if (msg == WM_LBUTTONDBLCLK)
        {
            ToggleFromVideoDoubleClick();
            return IntPtr.Zero;
        }

        return previousVideoProcPtr == IntPtr.Zero
            ? DefWindowProc(hWnd, msg, wParam, lParam)
            : CallWindowProc(previousVideoProcPtr, hWnd, msg, wParam, lParam);
    }

    /// <summary>原生视频窗口和主窗口都可能收到双击，用时间窗去重避免切换两次。</summary>
    private void ToggleFromVideoDoubleClick()
    {
        var now = DateTime.UtcNow;
        if ((now - lastVideoDoubleClick).TotalMilliseconds < 300)
            return;
        lastVideoDoubleClick = now;
        viewModel?.ToggleFullscreenCommand.Execute(null);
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

    private void CastButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || viewModel is null)
            return;

        CastMenu.Items.Clear();
        var targets = viewModel.Devices.Where(d => d.CanCast).ToList();
        if (targets.Count == 0)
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
            foreach (var device in targets)
            {
                var item = new MenuItem { Header = $"{device.Name} ({device.IpAddress})", Tag = device };
                item.Click += (_, _) => viewModel.CastToDeviceCommand.Execute(device);
                CastMenu.Items.Add(item);
            }
        }

        CastMenu.PlacementTarget = btn;
        CastMenu.IsOpen = true;
    }

    private void MainWindow_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && viewModel?.IsFullscreen == true)
            viewModel.ToggleFullscreenCommand.Execute(null);
    }

    private void SeekSlider_PreviewMouseDown(object sender, MouseButtonEventArgs e) => seeking = true;

    private void SeekSlider_PreviewMouseUp(object sender, MouseButtonEventArgs e) => seeking = false;

    private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (seeking && viewModel is not null)
            viewModel.SeekCommand.Execute(SeekSlider.Value);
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
