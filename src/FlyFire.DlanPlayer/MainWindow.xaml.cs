using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FlyFire.DlanPlayer.Models;
using FlyFire.DlanPlayer.ViewModels;

namespace FlyFire.DlanPlayer;

public partial class MainWindow : Window
{
    private MainViewModel? viewModel;
    private bool seeking;
    private WindowState previousWindowState = WindowState.Normal;

    // 无边框窗口最大化时默认铺满整屏（含任务栏），需拦截 WM_GETMINMAXINFO 把最大化范围限制在工作区
    private const int WM_GETMINMAXINFO = 0x0024;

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
        if (msg == WM_GETMINMAXINFO)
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
            if (viewModel?.IsFullscreen == true)
            {
                previousWindowState = WindowState;
                WindowState = WindowState.Maximized;
            }
            else
            {
                WindowState = previousWindowState == WindowState.Maximized ? WindowState.Normal : previousWindowState;
            }
        }

        if (e.PropertyName == nameof(MainViewModel.Scene))
            UpdateVideoViews();
    }

    private void UpdateVideoViews()
    {
        if (viewModel is null)
            return;

        var mediaPlayer = viewModel.PlaybackService.MediaPlayer;
        if (viewModel.Scene == AppScene.Fullscreen)
        {
            FullscreenVideoView.MediaPlayer = mediaPlayer;
            VideoView.MediaPlayer = null;
        }
        else if (viewModel.Scene == AppScene.Playing)
        {
            VideoView.MediaPlayer = mediaPlayer;
            FullscreenVideoView.MediaPlayer = null;
        }
        else
        {
            VideoView.MediaPlayer = null;
            FullscreenVideoView.MediaPlayer = null;
        }
    }

    private void CenterArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2)
            return;
        // 双击按钮/滑块等交互控件时不触发全屏
        if (e.OriginalSource is Button or Slider or TextBox or MenuItem)
            return;
        viewModel?.ToggleFullscreenCommand.Execute(null);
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
