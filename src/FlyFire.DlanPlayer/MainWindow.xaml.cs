using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Threading;
using FlyFire.DlanPlayer.Models;
using FlyFire.DlanPlayer.Services;
using FlyFire.DlanPlayer.ViewModels;

namespace FlyFire.DlanPlayer;

public partial class MainWindow : Window
{
    private readonly IHtmlPageService htmlPageService;
    private readonly ILocalizationService localizationService;
    private MainViewModel? viewModel;
    private bool seeking;
    private DispatcherTimer? seekRestoreTimer;
    private Popup? themePopup;
    private WindowState previousWindowState = WindowState.Normal;
    private Rect previousWindowRect;
    private bool previousTopmost;
    private bool isTrueFullscreen;

    /// <summary>启动后那 300ms 为抢前台做的临时置顶是否还在生效（不是用户的真实顶层设置）。</summary>
    public bool StartupTopmostActive { get; set; }

    /// <summary>撤掉临时置顶：既改 WPF 属性，也直接改 Win32 样式，防止属性和实际样式不同步。</summary>
    public void ClearStartupTopmost()
    {
        StartupTopmostActive = false;
        Topmost = false;
        SetWindowPos(WindowHandle, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }
    private double pendingSeekSeconds = -1;

    // 全屏浮层控制条：鼠标进入屏幕底部热区才浮出，离开热区并静置一段时间后收起
    private DispatcherTimer? fullscreenBarTimer;
    private DateTime lastFullscreenBarPoke = DateTime.MinValue;
    private IntPtr fullscreenBarHandle = IntPtr.Zero;
    private const double FullscreenBarHotZone = 130; // DIP，从窗口底边往上算
    private const double FullscreenBarHeight = 66;   // DIP
    private const int FullscreenBarHideDelayMs = 2200;

    // 无边框窗口最大化时默认铺满整屏（含任务栏），需拦截 WM_GETMINMAXINFO 把最大化范围限制在工作区
    private const int WM_GETMINMAXINFO = 0x0024;

    // VideoView 的 HwndHost 是原生 "static" 子窗口，没有 CS_DBLCLKS 样式：
    // 系统不会为它合成 WM_LBUTTONDBLCLK，所以只能监听 WM_LBUTTONDOWN 自行判定双击。
    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_MOUSEMOVE = 0x0200;
    // 必须是 WM_RBUTTONUP(0x0205)：0x0204 是 RBUTTONDOWN。
    // 在「按下」就弹菜单时，随后弹起的鼠标键会落在菜单第一项（播放/暂停）上把它激活，
    // 表现为「右键一弹菜单，播放状态就翻转」。
    private const int WM_RBUTTONUP = 0x0205;

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    private LowLevelMouseProc? mouseHookProc;
    private IntPtr mouseHookHandle = IntPtr.Zero;
    private IntPtr mainWindowHandle = IntPtr.Zero;
    private string? welcomePagePath;
    private DateTime lastVideoDoubleClick = DateTime.MinValue;
    private DateTime lastMouseDownTime = DateTime.MinValue;
    private int lastMouseDownX;
    private int lastMouseDownY;

    // 双击判定不再写死 400ms / 10px，取系统「双击速度、双击范围」：
    // Windows 默认双击间隔是 500ms，比原来的 400ms 宽松；用户把系统双击速度调慢、
    // 或副屏上合成有延迟、手速稍慢，固定 400ms 会把一次正常双击判成两次单击，
    // 表现正是"双击画面没反应，只是暂停了一下又继续"。
    private static int DoubleClickIntervalMs => Math.Max(200, (int)GetDoubleClickTime());
    private static int DoubleClickDistancePxX => Math.Max(4, GetSystemMetrics(SM_CXDOUBLECLK));
    private static int DoubleClickDistancePxY => Math.Max(4, GetSystemMetrics(SM_CYDOUBLECLK));

    // 双击发生在哪一点（屏幕物理像素）→ 全屏就用那一块显示器。
    // 双屏时窗口可能横跨两块屏，MonitorFromWindow 取的是「离窗口重心最近的屏」，会取错。
    private NativeRect? fullscreenAnchorMonitor;

    // 单击播放/暂停：延迟必须大于双击窗口，否则第二击还没落下，暂停就已经执行了
    private DispatcherTimer? singleClickTimer;
    private static int SingleClickDelayMs => DoubleClickIntervalMs + 60;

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
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point point);

    // GA_ROOT：取命中窗口的顶层根窗口，用于排除设置/关于等本进程其他窗口的点击
    private const uint GA_ROOT = 2;
    // GA_ROOTOWNER：全屏/副屏时 libVLC 的画面窗口可能被重挂成主窗口的 owned 弹出窗
    private const uint GA_ROOTOWNER = 3;

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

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

    // ---------------------------------------------------------------------
    // 多显示器全屏：必须以「窗口所在的那块显示器」为单位定位。
    // 早前用 SystemParameters.VirtualScreen*（虚拟桌面包住所有屏幕）定位，
    // 双屏时窗口会横跨两块屏幕，画面被按整块虚拟桌面居中裁切，
    // 于是主屏显示主画面、副屏露出一截——这就是"全屏跑到别的屏幕"的根因。
    // 这里直接用物理像素 + MonitorFromWindow 定位，绕开 DPI 换算误差。
    // ---------------------------------------------------------------------
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    // 双击速度（ms）与双击范围（像素）：取用户在系统里设的值，别自己写死
    private const int SM_CXDOUBLECLK = 36;
    private const int SM_CYDOUBLECLK = 37;

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(Point pt, uint dwFlags);
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    private Rect? previousPhysicalRect;

    private IntPtr WindowHandle => mainWindowHandle != IntPtr.Zero
        ? mainWindowHandle
        : new WindowInteropHelper(this).Handle;

    /// <summary>取窗口所在显示器的完整矩形（物理像素，含任务栏区域）。</summary>
    private NativeRect GetMonitorRect(IntPtr hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
        if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
            return info.rcMonitor;

        // 兜底：主屏工作区按当前 DPI 换算成物理像素
        var work = SystemParameters.WorkArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        return new NativeRect
        {
            Left = (int)Math.Round(work.Left * dpi.DpiScaleX),
            Top = (int)Math.Round(work.Top * dpi.DpiScaleY),
            Right = (int)Math.Round(work.Right * dpi.DpiScaleX),
            Bottom = (int)Math.Round(work.Bottom * dpi.DpiScaleY)
        };
    }

    /// <summary>取窗口所在显示器的可用工作区（物理像素，不含任务栏），用于限制普通最大化。</summary>
    private NativeRect GetMonitorWorkArea(IntPtr hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
        if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
            return info.rcWork;
        return GetMonitorRect(hwnd);
    }

    /// <summary>取某一点所在显示器的完整矩形（物理像素）。双屏全屏要按「用户点的那块屏」走。</summary>
    private static NativeRect? GetMonitorRectFromPoint(int x, int y)
    {
        var monitor = MonitorFromPoint(new Point(x, y), MONITOR_DEFAULTTONEAREST);
        var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
        if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info))
            return info.rcMonitor;
        return null;
    }

    /// <summary>
    /// 前台窗口是不是「自己这边的窗口」：主窗口本身，或者主窗口的 owned 弹出窗。
    /// 副屏/全屏时 libVLC 会把画面窗口重挂成主窗口的 owned 顶层窗，此时
    /// GetForegroundWindow() 不再等于主窗口句柄；以前这里硬比句柄，
    /// 于是副屏上的双击在第一步就被挡掉，连日志都不留一条。
    /// 设置/关于等独立窗口的根仍是它们自己，不会被误认成主窗口。
    /// </summary>
    private bool IsOursForeground(IntPtr foreground)
    {
        if (foreground == IntPtr.Zero || mainWindowHandle == IntPtr.Zero)
            return false;
        if (foreground == mainWindowHandle)
            return true;
        return GetAncestor(foreground, GA_ROOT) == mainWindowHandle ||
               GetAncestor(foreground, GA_ROOTOWNER) == mainWindowHandle;
    }

    private static Rect? GetWindowPhysicalRect(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r))
            return null;
        return new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    private delegate bool EnumChildWindowProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumChildWindowProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    /// <summary>
    /// 枚举主窗口下的子窗口，找出 libVLC 画面窗口，返回它的物理像素矩形（取面积最大的那个）。
    /// 双击命中判定不再依赖 WPF 的 DIP 几何：副屏、混合 DPI、跨屏拖动后
    /// TransformToAncestor 可能算偏，而这里和钩子里的鼠标坐标都是物理像素，与屏幕无关。
    /// </summary>
    private static Rect? GetVideoSurfacePhysicalRect(IntPtr root)
    {
        if (root == IntPtr.Zero)
            return null;

        Rect? best = null;
        double bestArea = 0;
        var cls = new StringBuilder(256);
        EnumChildWindowProc callback = (child, _) =>
        {
            if (!IsWindowVisible(child))
                return true;

            cls.Clear();
            GetClassName(child, cls, cls.Capacity);
            // libVLC 的视频窗口有两层：外层 "VLC video main"、内层 "VLC video output"
            if (!cls.ToString().StartsWith("VLC video", StringComparison.OrdinalIgnoreCase))
                return true;

            if (!GetWindowRect(child, out var r))
                return true;

            double w = r.Right - r.Left;
            double h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0)
                return true;

            if (w * h > bestArea)
            {
                bestArea = w * h;
                best = new Rect(r.Left, r.Top, w, h);
            }
            return true;
        };

        EnumChildWindows(root, callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return best;
    }

    /// <summary>
    /// 把窗口摆到指定显示器的物理矩形上：WPF 的 Left/Top/Width/Height 是 DIP，
    /// 用「当前物理尺寸 / 当前 DIP 尺寸」推出这块屏幕的实际缩放比再换算，
    /// 避免在高 DPI 或双屏不同缩放下尺寸又偏差一截。
    /// </summary>
    private void ApplyBounds(NativeRect monitor)
    {
        var before = GetWindowPhysicalRect(WindowHandle);
        var scaleX = 1.0;
        var scaleY = 1.0;
        if (before is { } b)
        {
            if (Width > 1) scaleX = b.Width / Width;
            if (Height > 1) scaleY = b.Height / Height;
        }
        if (scaleX <= 0 || double.IsNaN(scaleX)) scaleX = 1;
        if (scaleY <= 0 || double.IsNaN(scaleY)) scaleY = 1;

        Left = monitor.Left / scaleX;
        Top = monitor.Top / scaleY;
        Width = (monitor.Right - monitor.Left) / scaleX;
        Height = (monitor.Bottom - monitor.Top) / scaleY;
    }

    public MainWindow(IHtmlPageService htmlPageService, ILocalizationService localizationService)
    {
        this.htmlPageService = htmlPageService;
        this.localizationService = localizationService;
        InitializeComponent();

        // 欢迎页文案随语言切换即时重建；由本地化事件统一驱动，避免各处手工刷新
        localizationService.LanguageChanged += RefreshWelcomePage;

        // Slider 的 IsMoveToPointEnabled 类处理器会把 PreviewMouseDown 标记为 Handled，
        // 普通实例处理器收不到，导致 seeking 未置位、Seek 不执行、滑块被进度回调拉回。
        // 用 AddHandler(handledEventsToo:true) 保证点击时也能收到。
        SeekSlider.AddHandler(Slider.PreviewMouseDownEvent,
            new MouseButtonEventHandler(SeekSlider_PreviewMouseDown), handledEventsToo: true);
        SeekSlider.AddHandler(Slider.PreviewMouseUpEvent,
            new MouseButtonEventHandler(SeekSlider_PreviewMouseUp), handledEventsToo: true);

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
        Closing += (_, _) => SavePanelWidths();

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

        // 接受从资源管理器拖入的文件：OLE 拖放目标（主窗口）+ 老式 WM_DROPFILES 兜底，
        // 视频画面那个 HwndHost 子窗口在 UpdateVideoViews 里再补登记。
        RegisterOleDropTarget(mainWindowHandle);
        DragAcceptFiles(mainWindowHandle, true);
    }

    // ===== 从资源管理器拖入文件即播放 =====

    private const int WM_DROPFILES = 0x0233;
    private const uint DragQueryFileCount = 0xFFFFFFFF;
    private const uint DropEffectCopy = 1;
    private const uint DropEffectNone = 0;

    private readonly HashSet<IntPtr> dropSubclassedWindows = new();
    private readonly Dictionary<IntPtr, OleFileDropTarget> oleDropTargets = new();
    private readonly HashSet<IntPtr> oleDropAttempted = new();
    private static bool oleInitialized;
    private SUBCLASSPROC? dropSubclassProc;
    private EnumChildProc? dropEnumProc;
    private EnumChildProc? ieDropEnumProc;
    private readonly HashSet<IntPtr> ieDropLogged = new();

    // 视频留边背景：libVLC 的画面窗口（"VLC video output"）只覆盖真正有画面的那块，
    // 上下留边由宿主窗口（WPF 的 HwndHost，窗口类 "Static"）露出来，
    // 而 Static 类的默认背景是白色的——这就是"画面上方一条白带"的来源。
    // 这里在这些窗口的 WM_ERASEBKGND 里统一刷黑，与播放器黑底一致。
    private const int WM_ERASEBKGND = 0x0014;
    private const int WM_PAINT = 0x000F;
    private static IntPtr blackBackgroundBrush = IntPtr.Zero;

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateSolidBrush(int color);

    [DllImport("user32.dll")]
    private static extern int FillRect(IntPtr hdc, ref NativeRect rect, IntPtr brush);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT paintStruct);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT paintStruct);

    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT
    {
        public IntPtr hdc;
        public int fErase;
        public NativeRect rcPaint;
        public int fRestore;
        public int fIncUpdate;
        public IntPtr reserved0;
        public IntPtr reserved1;
        public IntPtr reserved2;
        public IntPtr reserved3;
    }


    private delegate IntPtr SUBCLASSPROC(IntPtr hWnd, int uMsg, IntPtr wParam, IntPtr lParam,
        UIntPtr uIdSubclass, IntPtr dwRefData);

    private delegate bool EnumChildProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINTL
    {
        public int x;
        public int y;
    }

    [ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IOleDropTarget
    {
        [PreserveSig] int DragEnter(
            [MarshalAs(UnmanagedType.Interface)] System.Runtime.InteropServices.ComTypes.IDataObject pDataObj,
            uint grfKeyState, POINTL pt, ref uint pdwEffect);

        [PreserveSig] int DragOver(uint grfKeyState, POINTL pt, ref uint pdwEffect);

        [PreserveSig] int DragLeave();

        [PreserveSig] int Drop(
            [MarshalAs(UnmanagedType.Interface)] System.Runtime.InteropServices.ComTypes.IDataObject pDataObj,
            uint grfKeyState, POINTL pt, ref uint pdwEffect);
    }

    /// <summary>
    /// 资源管理器的拖放走 OLE，只靠 DragAcceptFiles 收不到 Drop，
    /// 所以给主窗口和视频子窗口各注册一个 OLE 拖放目标。
    /// </summary>
    private sealed class OleFileDropTarget : IOleDropTarget
    {
        private readonly MainWindow owner;
        private bool hasFiles;

        public OleFileDropTarget(MainWindow owner)
        {
            this.owner = owner;
        }

        public int DragEnter(System.Runtime.InteropServices.ComTypes.IDataObject pDataObj, uint grfKeyState,
            POINTL pt, ref uint pdwEffect)
        {
            hasFiles = TryGetFiles(pDataObj, out var files) && files.Length > 0;
            pdwEffect = hasFiles ? DropEffectCopy : DropEffectNone;
            return 0;
        }

        public int DragOver(uint grfKeyState, POINTL pt, ref uint pdwEffect)
        {
            pdwEffect = hasFiles ? DropEffectCopy : DropEffectNone;
            return 0;
        }

        public int DragLeave()
        {
            hasFiles = false;
            return 0;
        }

        public int Drop(System.Runtime.InteropServices.ComTypes.IDataObject pDataObj, uint grfKeyState,
            POINTL pt, ref uint pdwEffect)
        {
            hasFiles = false;
            var ok = TryGetFiles(pDataObj, out var files) && files.Length > 0;
            pdwEffect = ok ? DropEffectCopy : DropEffectNone;
            if (ok)
                owner.OpenDroppedFile(files[0], files.Length);
            return 0;
        }

        private static bool TryGetFiles(System.Runtime.InteropServices.ComTypes.IDataObject? data, out string[] files)
        {
            files = Array.Empty<string>();
            if (data is null)
                return false;
            try
            {
                var wrapper = new System.Windows.DataObject(data);
                if (!wrapper.GetDataPresent(System.Windows.DataFormats.FileDrop))
                    return false;
                if (wrapper.GetData(System.Windows.DataFormats.FileDrop) is string[] paths && paths.Length > 0)
                {
                    files = paths;
                    return true;
                }
            }
            catch (Exception ex)
            {
                AppLog.Write($"读取拖入数据失败：{ex.Message}");
            }
            return false;
        }
    }

    [DllImport("ole32.dll")]
    private static extern int OleInitialize(IntPtr pvReserved);

    [DllImport("ole32.dll")]
    private static extern int RegisterDragDrop(IntPtr hwnd, IOleDropTarget pDropTarget);

    [DllImport("ole32.dll")]
    private static extern int RevokeDragDrop(IntPtr hwnd);

    [DllImport("shell32.dll", SetLastError = true)]
    private static extern void DragAcceptFiles(IntPtr hWnd, bool fAccept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder? lpszFile, uint cch);

    [DllImport("shell32.dll")]
    private static extern void DragFinish(IntPtr hDrop);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumChildProc lpEnumFunc, IntPtr lParam);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SUBCLASSPROC pfnSubclass, UIntPtr uIdSubclass,
        IntPtr dwRefData);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, int uMsg, IntPtr wParam, IntPtr lParam);

    /// <summary>
    /// 给某个窗口挂上我们的 OLE 拖放目标。
    /// force = true 时不去重：IE 内核每次导航后可能重新注册自己的目标，需要反复抢回来。
    /// </summary>
    private void RegisterOleDropTarget(IntPtr hwnd, bool force = false)
    {
        if (hwnd == IntPtr.Zero)
            return;
        if (!force && (oleDropTargets.ContainsKey(hwnd) || oleDropAttempted.Contains(hwnd)))
            return;
        oleDropAttempted.Add(hwnd);
        try
        {
            if (!oleInitialized)
            {
                OleInitialize(IntPtr.Zero);
                oleInitialized = true;
            }

            var target = new OleFileDropTarget(this);
            var hr = RegisterDragDrop(hwnd, target);
            if (hr == 0)
                oleDropTargets[hwnd] = target;
            else
            {
                oleDropTargets.Remove(hwnd);
                var clsBuf = new StringBuilder(128);
                GetClassName(hwnd, clsBuf, clsBuf.Capacity);
                if (force)
                    AppLog.Write($"接管拖放失败 hwnd={hwnd} class={clsBuf} hr=0x{hr:X8}");
                else
                    AppLog.Write($"RegisterDragDrop 失败 hwnd={hwnd} class={clsBuf} hr=0x{hr:X8}");
            }
        }
        catch (Exception ex)
        {
            AppLog.Write($"登记 OLE 拖放失败：{ex.Message}");
        }
    }

    private static bool IsIeKernelWindow(string className) =>
        className.Equals("Shell Embedding", StringComparison.OrdinalIgnoreCase) ||
        className.Equals("Shell DocObject View", StringComparison.OrdinalIgnoreCase) ||
        className.Equals("Internet Explorer_Server", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 欢迎页是 IE 内核的 WebBrowser，它自带拖放目标，会把拖进去的文件当网址导航
    /// 变成「无法访问此页」。这里撤掉 IE 的目标，换成我们的，拖拽就回到正常播放路径。
    /// </summary>
    private void TakeOverIeDropTargets()
    {
        if (mainWindowHandle == IntPtr.Zero)
            return;

        ieDropEnumProc ??= (h, _) =>
        {
            var cls = new StringBuilder(256);
            GetClassName(h, cls, cls.Capacity);
            var name = cls.ToString();
            if (!IsIeKernelWindow(name))
                return true;

            try
            {
                RevokeDragDrop(h);
            }
            catch (Exception ex)
            {
                AppLog.Write($"RevokeDragDrop 失败（{name}）：{ex.Message}");
            }
            RegisterOleDropTarget(h, force: true);
            if (oleDropTargets.ContainsKey(h) && ieDropLogged.Add(h))
                AppLog.Write($"已接管欢迎页拖放 hwnd={h} class={name}");
            return true;
        };

        try
        {
            EnumChildWindows(mainWindowHandle, ieDropEnumProc, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            AppLog.Write($"接管欢迎页拖放失败：{ex}");
        }
    }

    /// <summary>
    /// 视频画面是 libVLC 的独立子窗口，拖上去时消息落在它身上，
    /// 所以主窗口和这些子窗口都要登记成拖放目标。
    /// </summary>
    private void EnsureDropTargetsOnVideoWindows()
    {
        if (mainWindowHandle == IntPtr.Zero)
            return;

        RegisterOleDropTarget(mainWindowHandle);

        dropSubclassProc ??= DropSubclassProc;
        dropEnumProc ??= (h, _) =>
        {
            if (dropSubclassedWindows.Contains(h))
                return true;

            var cls = new StringBuilder(256);
            GetClassName(h, cls, cls.Capacity);
            var name = cls.ToString();
            var isVideoSurface =
                name.StartsWith("VLC video", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Static", StringComparison.OrdinalIgnoreCase);
            if (!isVideoSurface)
                return true;

            RegisterOleDropTarget(h);
            DragAcceptFiles(h, true);
            if (dropSubclassProc is not null && SetWindowSubclass(h, dropSubclassProc, (UIntPtr)1, IntPtr.Zero))
            {
                dropSubclassedWindows.Add(h);
                // 立刻重画一次，让刚接管的白底马上变成黑底（否则要等下一次尺寸变化才刷新）
                InvalidateRect(h, IntPtr.Zero, true);
                AppLog.Write($"视频窗口接管（拖放 + 黑底）：class={name} hwnd={h}");
            }
            return true;
        };

        try
        {
            EnumChildWindows(mainWindowHandle, dropEnumProc, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            AppLog.Write($"登记视频窗口拖放失败：{ex}");
        }

        TakeOverIeDropTargets();
    }

    private IntPtr DropSubclassProc(IntPtr hWnd, int uMsg, IntPtr wParam, IntPtr lParam,
        UIntPtr uIdSubclass, IntPtr dwRefData)
    {
        if (uMsg == WM_DROPFILES)
        {
            HandleDroppedFiles(wParam);
            return IntPtr.Zero;
        }

        if (uMsg == WM_ERASEBKGND || uMsg == WM_PAINT)
        {
            // 视频宿主窗口是 "Static" 类，默认底是按钮灰（#F0F0F0），而且它是自己
            // 在 WM_PAINT 里画的，只拦 WM_ERASEBKGND 没用。这里两种消息都接管：
            // 统一按客户区刷黑，跟播放器黑底一致，留边不会再露出灰白条。
            try
            {
                if (blackBackgroundBrush == IntPtr.Zero)
                    blackBackgroundBrush = CreateSolidBrush(0); // RGB(0,0,0)

                if (blackBackgroundBrush != IntPtr.Zero)
                {
                    if (uMsg == WM_PAINT)
                    {
                        var hdc = BeginPaint(hWnd, out var ps);
                        if (hdc != IntPtr.Zero)
                        {
                            if (GetClientRect(hWnd, out var client))
                                FillRect(hdc, ref client, blackBackgroundBrush);
                            EndPaint(hWnd, ref ps);
                            return IntPtr.Zero;
                        }
                    }
                    else if (GetClientRect(hWnd, out var client) &&
                             FillRect(wParam, ref client, blackBackgroundBrush) != 0)
                    {
                        return new IntPtr(1);
                    }
                }
            }
            catch
            {
                // 刷不上就退回默认处理
            }
        }

        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    private void HandleDroppedFiles(IntPtr hDrop)
    {
        try
        {
            var count = DragQueryFile(hDrop, DragQueryFileCount, null, 0);
            string? first = null;
            for (uint i = 0; i < count; i++)
            {
                var length = DragQueryFile(hDrop, i, null, 0);
                if (length == 0)
                    continue;
                var buffer = new StringBuilder((int)length + 1);
                DragQueryFile(hDrop, i, buffer, (uint)buffer.Capacity);
                first ??= buffer.ToString();
            }

            if (!string.IsNullOrWhiteSpace(first))
                OpenDroppedFile(first, (int)count);
        }
        catch (Exception ex)
        {
            AppLog.Write($"处理拖入文件失败：{ex}");
        }
        finally
        {
            try
            {
                DragFinish(hDrop);
            }
            catch (Exception ex)
            {
                AppLog.Write($"DragFinish 失败：{ex.Message}");
            }
        }
    }

    /// <summary>
    /// 拖进来的文件直接开播，不需要再点一次。
    /// </summary>
    private void OpenDroppedFile(string path, int count)
    {
        if (string.IsNullOrWhiteSpace(path) || viewModel is null)
            return;
        if (Directory.Exists(path))
        {
            AppLog.Write($"忽略拖入的文件夹：{path}");
            StatusHint(viewModel.L("StatusDropFolder"));
            return;
        }
        AppLog.Write($"拖入文件：{path}（共 {count} 个）");
        Activate();
        _ = viewModel.OpenPathAsync(path);
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        // 本地化服务是 DI 单例，窗口关闭后必须退订，避免持有已关闭窗口引用
        localizationService.LanguageChanged -= RefreshWelcomePage;

        // 计时器与事件同样要退订：否则窗口关掉后 DispatcherTimer 还会回调
        // PlayPauseCommand / 恢复进度条，对已释放的控件与播放器操作
        singleClickTimer?.Stop();
        seekRestoreTimer?.Stop();
        if (fullscreenBarTimer is not null)
        {
            fullscreenBarTimer.Stop();
            fullscreenBarTimer.Tick -= FullscreenBarTimer_Tick;
            fullscreenBarTimer = null;
        }
        if (viewModel is not null)
        {
            viewModel.PropertyChanged -= ViewModel_PropertyChanged;
            viewModel.PlaybackReady -= UpdateVideoViews;
        }
        if (mouseHookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(mouseHookHandle);
            mouseHookHandle = IntPtr.Zero;
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var msg = wParam.ToInt32();

            // 全屏播放时鼠标移到屏幕底部 → 浮出控制条。
            // 视频画面是 libVLC 的 HwndHost，WPF 的 MouseMove 在它上面收不全，
            // 所以这一层只能继续借全局钩子；代价是只在「真全屏 + 前台是本窗口」时才算几何。
            if (msg == WM_MOUSEMOVE)
            {
                if (isTrueFullscreen)
                    HandleFullscreenBarPointer(lParam);
                return CallNextHookEx(mouseHookHandle, nCode, wParam, lParam);
            }

            // 播放中在画面上按右键 → 弹播放菜单（与双击同样走钩子，绕开 HwndHost 吞消息）
            if (msg == WM_RBUTTONUP)
            {
                HandleVideoRightClick(lParam);
                return CallNextHookEx(mouseHookHandle, nCode, wParam, lParam);
            }
        }

        if (nCode >= 0 && wParam.ToInt32() == WM_LBUTTONDOWN)
        {
            try
            {
                var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                var now = DateTime.UtcNow;

                // 这是 WH_MOUSE_LL 全局钩子，整个系统每一次左键都会进到这里。
                // 第一道闸用「命中的窗口是否属于本进程」：两次极轻的 API 调用（不跨进程读内存），
                // 目的是把别的程序里的点击彻底挡在双击计时之外——否则用户在一览器里连点两下、
                // 再切回播放器在同一屏幕位置点一下，会因「时间 < 400 ms 且坐标差 < 10 px」
                // 被误判成双击，本该暂停却直接进了全屏。
                var hitWnd = WindowFromPoint(new Point(data.Pt.X, data.Pt.Y));
                GetWindowThreadProcessId(hitWnd, out var hitPid);
                var selfPid = (uint)Environment.ProcessId;
                if (hitPid != selfPid)
                    return CallNextHookEx(mouseHookHandle, nCode, wParam, lParam);

                // 时间戳+双击判定放在这里、早于前台窗口判断：窗口在后台时，第一次点击只负责
                // 激活窗口（此时前台窗口还不是主窗口），若跳过记录，"从别的程序点回播放器
                // 再立刻双击画面"会找不到上一次点击而被判成单击，用户得再双击一次才能进全屏。
                // 注意记录范围已由上面的进程归属闸限定为本进程窗口内的点击。
                var isDouble =
                    (now - lastMouseDownTime).TotalMilliseconds <= DoubleClickIntervalMs &&
                    Math.Abs(data.Pt.X - lastMouseDownX) <= DoubleClickDistancePxX &&
                    Math.Abs(data.Pt.Y - lastMouseDownY) <= DoubleClickDistancePxY;
                var gapMs = (now - lastMouseDownTime).TotalMilliseconds;
                var dxPx = Math.Abs(data.Pt.X - lastMouseDownX);
                var dyPx = Math.Abs(data.Pt.Y - lastMouseDownY);
                lastMouseDownTime = now;
                lastMouseDownX = data.Pt.X;
                lastMouseDownY = data.Pt.Y;

                // 第二道闸：前台不是「自己这边」的窗口就直接放行，绝不在别的程序里
                // 枚举子窗口、跑 TransformToAncestor、写日志（那会让全系统点击都变卡）。
                // 注意这里认「主窗口或其 owned 弹出窗」：副屏/全屏时 libVLC 会把画面窗口
                // 重挂成主窗口的 owned 顶层窗，前台句柄就不再等于主窗口，
                // 以前硬比句柄会把副屏上的双击整个挡掉（连日志都没有）。
                var foreground = GetForegroundWindow();
                if (!IsOursForeground(foreground))
                {
                    if (isDouble)
                        LogDoubleClick($"DBL-REJECT reason=foreground fg={foreground} main={mainWindowHandle} " +
                                       $"at={data.Pt.X},{data.Pt.Y}");
                    return CallNextHookEx(mouseHookHandle, nCode, wParam, lParam);
                }

                // 诊断：确认本次点击究竟命中哪个窗口（static 视频子窗口 / 命中层 / 主窗口）
                var cls = new StringBuilder(256);
                GetClassName(hitWnd, cls, cls.Capacity);

                var local = PointFromScreen(new System.Windows.Point(data.Pt.X, data.Pt.Y));

                // 浮层控制条是「压在画面上」的 WPF 元素，点它不该被当成点画面（否则暂停/继续）
                if (IsPointInsideFullscreenBar(data.Pt.X, data.Pt.Y))
                    return CallNextHookEx(mouseHookHandle, nCode, wParam, lParam);

                var center = CenterArea.TransformToAncestor(this)
                    .TransformBounds(new Rect(0, 0, CenterArea.ActualWidth, CenterArea.ActualHeight));
                var hitArea = center.Contains(local);

                // 几何判定之外再给一条兜底：命中的就是 VLC 画面窗口（或它的 static 宿主）时，
                // 一定算"点在画面上"。副屏、跨屏拖动、DPI 混合等情况下
                // TransformToAncestor 算出的矩形偶尔会偏，导致双击画面没反应。
                // 注意 VLC 在这代 libVLC 里有两层窗口：外层 "VLC video main"、内层 "VLC video output"，
                // 只匹配 output 会漏掉视频尚未起第一帧时点到的外层，所以按前缀 "VLC video" 匹配。
                var clsText = cls.ToString();
                var isVideoSurface =
                    clsText.StartsWith("VLC video", StringComparison.OrdinalIgnoreCase) ||
                    clsText.StartsWith("Static", StringComparison.OrdinalIgnoreCase);

                // 物理像素兜底：点是否落在 libVLC 画面窗口的实际矩形内。
                // 双屏/混合 DPI 下 hitArea（DIP）可能算偏，这条与屏幕无关。
                var videoRect = GetVideoSurfacePhysicalRect(mainWindowHandle);
                var inVideoRect = videoRect is { } vr && vr.Contains(data.Pt.X, data.Pt.Y);

                // 关键：命中窗口的顶层根窗口必须就是主窗口。
                // 设置/关于窗口同属本进程，若只用进程归属判定，点设置菜单的 ComboBox/TabItem
                // 会被误判成视频区单击 → 误推 Play/Pause → 投屏中的电视画面中断。
                // 全屏/副屏时 libVLC 可能把画面窗口重挂成主窗口的 owned 弹出窗，
                // 所以再把 GA_ROOTOWNER 也认作主窗口。
                var rootWnd = GetAncestor(hitWnd, GA_ROOT);
                var ownerWnd = GetAncestor(hitWnd, GA_ROOTOWNER);
                var isMainWindowHit =
                    (rootWnd != IntPtr.Zero && rootWnd == mainWindowHandle) ||
                    (ownerWnd != IntPtr.Zero && ownerWnd == mainWindowHandle);

                var onVideo = (hitArea || isVideoSurface || inVideoRect) && isMainWindowHit && hitPid == selfPid;

                if (viewModel?.Scene is AppScene.Playing or AppScene.Fullscreen)
                {
                    if (isDouble)
                        LogDoubleClick($"DBL at={data.Pt.X},{data.Pt.Y} gap={gapMs:F0}ms d=({dxPx},{dyPx}) hitArea={hitArea} " +
                                       $"videoSurface={isVideoSurface} inVideoRect={inVideoRect} " +
                                       $"videoRect={(videoRect is { } v ? $"({v.Left:F0},{v.Top:F0},{v.Width:F0},{v.Height:F0})" : "null")} " +
                                       $"local=({local.X:F0},{local.Y:F0}) " +
                                       $"centerRect=({center.X:F0},{center.Y:F0},{center.Width:F0},{center.Height:F0}) " +
                                       $"winRect={GetWindowPhysicalRect(mainWindowHandle)} " +
                                       $"cls={cls} pid={hitPid} self={hitPid == selfPid} " +
                                       $"root={rootWnd} owner={ownerWnd} mainHit={isMainWindowHit} " +
                                       $"main={mainWindowHandle} accept={onVideo}");
                    else if (onVideo)
                        // 点在画面上却没判成双击：把「间隔/位移」记下来。
                        // 这正是"双击没反应"的两种典型原因（间隔超过双击速度、两次落点差太多），
                        // 有这一行就能直接看出是判定问题还是别的问题。
                        LogDoubleClick($"CLICK at={data.Pt.X},{data.Pt.Y} gap={gapMs:F0}ms d=({dxPx},{dyPx}) " +
                                       $"limit={DoubleClickIntervalMs}ms/{DoubleClickDistancePxX}px " +
                                       $"cls={cls} foreground={foreground} main={mainWindowHandle}");

                    // 用「顶层根窗口（或根所有者）== 主窗口」判定：既能覆盖 static/VLC 子窗口的点击
                    // （其根仍是主窗口），又能排除设置/关于等本进程其他窗口的误触。
                    if (onVideo)
                    {
                        if (isDouble)
                        {
                            // 双击：取消待执行的单击，切换全屏。
                            // 先记下双击点所在的那块显示器，全屏就铺到这块屏上（双屏必须这样做）。
                            fullscreenAnchorMonitor = GetMonitorRectFromPoint(data.Pt.X, data.Pt.Y);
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

    private static readonly object DoubleClickLogGate = new();

    private static void LogDoubleClick(string message)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FlyFire DLAN Player", "logs");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "doubleclick.log");
            var line = $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}";
            lock (DoubleClickLogGate)
            {
                // 钩子线程和 UI 线程都会写，必须串行；并且要限长，否则会一路涨到几百 MB。
                // 轮转只做"删掉重来"，绝不读全文再重写：这段代码跑在 WH_MOUSE_LL 回调里，
                // 超过 LowLevelHooksTimeout（默认 300 ms）Windows 会直接摘掉钩子，
                // 表现就是"双击全屏某次之后彻底失灵"，且不报错。
                const long maxBytes = 512 * 1024;
                if (File.Exists(path) && new FileInfo(path).Length > maxBytes)
                    File.Delete(path);
                File.AppendAllText(path, line);
            }
        }
        catch
        {
            // 日志失败不影响播放
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // 拖进来的文件：主窗口与视频子窗口都会走到这里（子窗口用子类化转过来）
        if (msg == WM_DROPFILES)
        {
            handled = true;
            HandleDroppedFiles(wParam);
            return IntPtr.Zero;
        }

        // 普通最大化限制在工作区避开任务栏；真全屏时不限制，让画面覆盖任务栏。
        // 工作区必须取「窗口当前所在显示器」的，用 SystemParameters.WorkArea 会永远拿到主屏，
        // 双屏下副屏最大化会被限制成主屏尺寸。
        if (msg == WM_GETMINMAXINFO && !isTrueFullscreen)
        {
            var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            var work = GetMonitorWorkArea(hwnd);
            info.MaxPosition.X = work.Left;
            info.MaxPosition.Y = work.Top;
            info.MaxSize.X = work.Right - work.Left;
            info.MaxSize.Y = work.Bottom - work.Top;
            Marshal.StructureToPtr(info, lParam, false);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ApplySavedPanelWidths();
        TryPinToTaskbarOnce();
        WelcomeBrowser.Navigated += WelcomeBrowser_Navigated;
        RefreshWelcomePage();
        viewModel?.InitializeCommand.Execute(null);
    }

    /// <summary>
    /// 首次运行时试一次把图标固定到任务栏。
    /// Win10 1703 及更早的 shell 还认 taskbarpin 动词，能真固定；1709 之后系统把这个动词删了，
    /// 调用不报错也不生效，只能事后查固定目录，查不到就在状态栏提示用户右键固定一次。
    /// </summary>
    private void TryPinToTaskbarOnce()
    {
        if (viewModel is null || viewModel.Settings.TaskbarPinAttempted)
            return;

        viewModel.Settings.TaskbarPinAttempted = true;
        viewModel.Settings.Save();

        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || TaskbarPinService.IsPinned(exe))
            return;

        TaskbarPinService.RequestPin(exe);

        // 旧系统上是同步生效的，给 shell 一点时间；新系统上这 1.2 秒查不到就按「不支持」处理
        var delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        delay.Tick += (_, _) =>
        {
            delay.Stop();
            if (viewModel is null)
                return;

            if (TaskbarPinService.IsPinned(exe))
            {
                AppLog.Write("任务栏图标：已自动固定");
                return;
            }

            AppLog.Write("任务栏图标：本机系统不支持自动固定，已提示用户右键固定");
            // 启动这几秒状态栏还在刷发现设备/加载目录，延后再写，免得提示被立刻覆盖
            var hint = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            hint.Tick += (_, _) =>
            {
                hint.Stop();
                if (viewModel is not null)
                    viewModel.StatusText = viewModel.L("StatusTaskbarPinHint");
            };
            hint.Start();
        };
        delay.Start();
    }

    /// <summary>按上次记住的宽度还原左右栏；没有记录时保持 XAML 里的 240。</summary>
    private void ApplySavedPanelWidths()
    {
        if (viewModel is null)
            return;

        LeftColumn.Width = new GridLength(viewModel.Settings.LeftPanelWidth);
        RightColumn.Width = new GridLength(viewModel.Settings.RightPanelWidth);
    }

    /// <summary>关窗时把两栏各自的宽度写进设置。</summary>
    private void SavePanelWidths()
    {
        if (viewModel is null || viewModel.IsFullscreen)
            return;

        var left = (int)Math.Round(LeftColumn.ActualWidth);
        var right = (int)Math.Round(RightColumn.ActualWidth);
        if (left < 160 || right < 160)
            return;

        viewModel.Settings.LeftPanelWidth = left;
        viewModel.Settings.RightPanelWidth = right;
        viewModel.Settings.Save();
    }

    /// <summary>
    /// 欢迎页是 IE 内核控件，它自己就能把拖进来的文件当网址导航成一页「无法访问此页」。
    /// 撤掉它的拖放目标之后应该不会再发生；万一还是被导航走了（例如拖到网页里的可点击区域），
    /// 这里把欢迎页恢复回来，并把拖放目标重新抢一遍。
    /// </summary>
    private void WelcomeBrowser_Navigated(object sender, NavigationEventArgs e)
    {
        TakeOverIeDropTargets();

        if (e?.Uri is not { IsFile: true } uri)
            return;

        var local = uri.LocalPath;
        var isWelcomePage = !string.IsNullOrEmpty(welcomePagePath) &&
                            string.Equals(local, welcomePagePath, StringComparison.OrdinalIgnoreCase);
        var looksLikeHtml = local.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) ||
                            local.EndsWith(".html", StringComparison.OrdinalIgnoreCase);
        if (isWelcomePage || looksLikeHtml)
            return;

        AppLog.Write($"欢迎页被拖放导航到本地文件，已恢复：{local}");
        RefreshWelcomePage();
    }

    /// <summary>
    /// 欢迎页按当前语言重新生成 HTML（版本号读程序集，不再依赖静态 Welcome.htm）。
    /// 优先落盘后按文件 URI 导航：NavigateToString 生成的文档没有基址，
    /// Logo 的相对路径必然 404（换语言重建页面后就只剩破图）；落盘失败才回退内联 data URI。
    /// </summary>
    private void RefreshWelcomePage()
    {
        void Navigate()
        {
            var page = htmlPageService.WriteWelcomePage();
            if (!string.IsNullOrWhiteSpace(page) && File.Exists(page))
            {
                welcomePagePath = page;
                WelcomeBrowser.Navigate(new Uri(page));
                return;
            }

            WelcomeBrowser.NavigateToString(htmlPageService.BuildWelcomeHtml());
        }

        var dispatcher = Dispatcher;
        if (dispatcher.CheckAccess())
            Navigate();
        else
            dispatcher.BeginInvoke(new Action(Navigate));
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
        if (e.PropertyName == nameof(MainViewModel.CurrentFlowDirection))
        {
            FlowDirection = viewModel?.CurrentFlowDirection ?? FlowDirection.LeftToRight;
        }
        if (e.PropertyName == nameof(MainViewModel.IsFullscreen))
        {
            var fullscreen = viewModel?.IsFullscreen == true;
            // 进出全屏都先把浮层控制条收起来，交给鼠标热区重新触发
            HideFullscreenBar();
            // 全屏时收起左右栏，让中间唯一的 VideoView 铺满窗口；退出后回到用户各自拖出来的宽度
            var savedLeft = viewModel?.Settings.LeftPanelWidth ?? 240;
            var savedRight = viewModel?.Settings.RightPanelWidth ?? 240;
            // 宽度被压到 0 时 MinWidth 会顶回来，全屏期间临时放开下限
            LeftColumn.MinWidth = fullscreen ? 0 : 160;
            RightColumn.MinWidth = fullscreen ? 0 : 160;
            LeftColumn.Width = new GridLength(fullscreen ? 0 : savedLeft);
            RightColumn.Width = new GridLength(fullscreen ? 0 : savedRight);

            if (fullscreen)
            {
                previousWindowState = WindowState;                previousWindowRect = new Rect(Left, Top, Width, Height);
                // 启动时那 300ms 的「抢前台临时置顶」不算用户的真实状态，
                // 否则刚开程序就双击全屏，退出后会把窗口永久留在置顶。
                previousTopmost = StartupTopmostActive ? false : Topmost;

                var hwnd = WindowHandle;
                previousPhysicalRect = GetWindowPhysicalRect(hwnd);
                isTrueFullscreen = true;

                // 先退出最大化再铺满「当前这块」显示器。
                // 只用 SetWindowPos 会被 WPF 的布局回填覆盖（WPF 自己记着 Left/Top/Width/Height），
                // 所以两段走：先按 DPI 换算写 WPF 属性，布局跑完再按物理像素校一次。
                WindowState = WindowState.Normal;
                Topmost = true; // 压住任务栏与其他悬浮窗

                // 有双击锚点就按「用户点的那块屏」全屏；没有锚点（控制条按钮、快捷键等）才退回按窗口取。
                var monitor = fullscreenAnchorMonitor ?? GetMonitorRect(hwnd);
                fullscreenAnchorMonitor = null;
                ApplyBounds(monitor);

                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    // 这条回调是异步排队的：用户可能已经退出全屏了。
                    // 不加这个守卫就会在退出后重新把窗口设成 HWND_TOPMOST，
                    // 而 WPF 的 Topmost 属性此时是 false，之后再没人会把它撤掉 —— 窗口就永远压在最上层。
                    if (!isTrueFullscreen)
                        return;
                    var m = GetMonitorRect(WindowHandle);
                    var actual = GetWindowPhysicalRect(WindowHandle);
                    if (actual is { } a &&
                        (a.Left != m.Left || a.Top != m.Top ||
                         a.Width != m.Right - m.Left || a.Height != m.Bottom - m.Top))
                    {
                        SetWindowPos(WindowHandle, HWND_TOPMOST, m.Left, m.Top,
                            m.Right - m.Left, m.Bottom - m.Top, SWP_SHOWWINDOW);
                    }
                }));

                LogDoubleClick($"进入全屏 显示器=({monitor.Left},{monitor.Top})-({monitor.Right},{monitor.Bottom}) " +
                               $"尺寸={monitor.Right - monitor.Left}x{monitor.Bottom - monitor.Top} " +
                               $"窗口实况={previousPhysicalRect}");
            }
            else
            {
                isTrueFullscreen = false;
                fullscreenAnchorMonitor = null;
                WindowState = WindowState.Normal;
                Topmost = previousTopmost;
                // WPF 只在 Topmost 值真的变化时才动 Win32 样式；若中途被 SetWindowPos(HWND_TOPMOST)
                // 或外部工具置顶过，属性可能已经是 false 而窗口仍带 WS_EX_TOPMOST，这里显式撤一次。
                SetWindowPos(WindowHandle, previousTopmost ? HWND_TOPMOST : HWND_NOTOPMOST,
                    0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

                Left = previousWindowRect.Left;
                Top = previousWindowRect.Top;
                Width = previousWindowRect.Width;
                Height = previousWindowRect.Height;
                WindowState = previousWindowState;
                previousPhysicalRect = null;
                LogDoubleClick("退出全屏");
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

        // HwndHost 的子窗口（以及 libVLC 之后创建的 "VLC video output"）是按需生成的，
        // 起播后再补登记拖放目标，并延后再补一次，确保画面区也能接住拖入的文件。
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(EnsureDropTargetsOnVideoWindows));
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            var retry = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            retry.Tick += (_, _) =>
            {
                retry.Stop();
                EnsureDropTargetsOnVideoWindows();
            };
            retry.Start();
        }));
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

    /// <summary>用鼠标当前位置（屏幕物理像素）当作全屏锚点：全屏就铺到光标所在那块屏。</summary>
    private void SetFullscreenAnchorFromCursor()
    {
        try
        {
            if (GetCursorPos(out var p))
                fullscreenAnchorMonitor = GetMonitorRectFromPoint(p.X, p.Y);
        }
        catch
        {
            fullscreenAnchorMonitor = null;
        }
    }

    private void VideoHitArea_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2)
            return;
        LogDoubleClick("透明命中层收到双击");
        SetFullscreenAnchorFromCursor();
        ToggleFromVideoDoubleClick();
    }

    private void CenterArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2)
            return;
        // 双击按钮/滑块等交互控件时不触发全屏
        if (e.OriginalSource is Button or Slider or TextBox or MenuItem)
            return;
        SetFullscreenAnchorFromCursor();
        ToggleFromVideoDoubleClick();
    }

    private void AudioButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || viewModel is null)
            return;

        try
        {
            BuildAudioMenu(AudioMenu.Items);
        }
        catch (Exception ex)
        {
            AppLog.Write($"构建音频输出菜单失败：{ex}");
            AudioMenu.IsOpen = false;
            StatusHint(viewModel.L("StatusMenuBuildFailed"));
            return;
        }

        AudioMenu.PlacementTarget = btn;
        AudioMenu.IsOpen = true;
    }

    /// <summary>
    /// 音频输出菜单：控制条按钮与播放右键菜单共用同一套构建逻辑。
    /// </summary>
    private void BuildAudioMenu(ItemCollection target)
    {
        if (viewModel is null)
            return;

        target.Clear();
        // 内核已起时以 libVLC 的当前设备为准（可能已被自动回退）；未起播时显示上次保存的选择，
        // 否则重启后菜单会把「系统默认」勾上，与真实将要生效的设备不一致。
        var current = viewModel.PlaybackService.IsInitialized
            ? viewModel.PlaybackService.CurrentAudioDeviceId
            : viewModel.SavedAudioDeviceId;

        var defaultItem = new MenuItem
        {
            Header = viewModel.L("SystemDefault"),
            IsCheckable = true,
            IsChecked = string.IsNullOrWhiteSpace(current),
            Foreground = new SolidColorBrush(Color.FromRgb(200, 200, 200))
        };
        defaultItem.Click += (_, _) =>
        {
            viewModel.SetAudioDevice(null);
            StatusHint(viewModel.L("AudioSwitchedDefault"));
        };
        target.Add(defaultItem);

        var devices = viewModel.PlaybackService.GetAudioDevices();
        if (devices.Count == 0)
        {
            target.Add(new MenuItem
            {
                Header = viewModel.L("NoAudioDevices"),
                IsEnabled = false,
                Foreground = new SolidColorBrush(Color.FromRgb(154, 154, 154))
            });
        }
        else
        {
            foreach (var device in devices)
            {
                // libVLC 枚举结果里通常含一个显示名就叫「默认 / Default」的设备，
                // 它与上面的「系统默认」是同一语义，过滤掉避免两个默认项并存造成困惑。
                var name = device.DisplayName;
                if (string.IsNullOrWhiteSpace(name) ||
                    string.Equals(name, "默认", StringComparison.Ordinal) ||
                    string.Equals(name, "Default", StringComparison.OrdinalIgnoreCase))
                    continue;

                var item = new MenuItem
                {
                    Header = name,
                    Tag = device.DeviceIdentifier,
                    IsCheckable = true,
                    IsChecked = string.Equals(current, device.DeviceIdentifier, StringComparison.Ordinal)
                };
                item.Click += (_, _) =>
                {
                    viewModel.SetAudioDevice(device.DeviceIdentifier);
                    StatusHint(viewModel.L("AudioSwitchedTo", name));
                };
                target.Add(item);
            }
        }
    }

    /// <summary>
    /// 字幕菜单：外挂字幕、字幕轨切换、延迟微调、第二条字幕。
    /// 菜单内容每次点击时重建，这样运行中刚加载的外挂轨能立刻出现在列表里。
    /// </summary>
    private void SubtitleButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || viewModel is null)
            return;

        // 菜单是每次点击现搭的：任何一处 XAML 样式/模板问题都可能在生成容器时抛异常。
        // 弹个菜单失败绝不能连播放一起带走，所以整段兜住，只在状态栏提示。
        try
        {
            BuildSubtitleMenu(SubtitleMenu.Items);
        }
        catch (Exception ex)
        {
            AppLog.Write($"构建字幕菜单失败：{ex}");
            SubtitleMenu.IsOpen = false;
            StatusHint(viewModel.L("StatusMenuBuildFailed"));
            return;
        }

        SubtitleMenu.PlacementTarget = btn;
        SubtitleMenu.IsOpen = true;
    }

    private void BuildSubtitleMenu(ItemCollection target)
    {
        if (viewModel is null)
            return;

        target.Clear();
        var normal = new SolidColorBrush(Color.FromRgb(200, 200, 200));
        var dim = new SolidColorBrush(Color.FromRgb(154, 154, 154));

        // 禁用占位行代替 Separator：全局 MenuItem 样式套到 Separator 上会触发类型不匹配崩溃
        static MenuItem Divider() => new() { IsEnabled = false, Height = 1, Margin = new Thickness(6, 3, 6, 3) };

        var loadItem = new MenuItem { Header = viewModel.L("LoadSubtitle"), Foreground = normal };
        loadItem.Click += (_, _) => viewModel.LoadSubtitleFileCommand.Execute(null);
        target.Add(loadItem);

        target.Add(Divider());

        // 字幕轨：Id<0 为关闭，其余为内嵌轨或运行中加载的外挂轨
        var current = viewModel.PlaybackService.SubtitleTrack;
        var trackRoot = new MenuItem { Header = viewModel.L("SubtitleTrackLabel"), Foreground = normal };
        foreach (var track in viewModel.SubtitleTracks)
        {
            var id = track.Id;
            var trackItem = new MenuItem
            {
                Header = id < 0 ? viewModel.L("Off") : track.Name,
                IsCheckable = true,
                IsChecked = id == current,
                Foreground = normal
            };
            trackItem.Click += (_, _) => viewModel.SetSubtitleTrackCommand.Execute(id);
            trackRoot.Items.Add(trackItem);
        }
        target.Add(trackRoot);

        // 延迟微调：字幕对不上口型时按 0.5 秒步进调
        var delaySeconds = viewModel.PlaybackService.SubtitleDelayMs / 1000.0;
        var delayRoot = new MenuItem { Header = viewModel.L("SubtitleDelayValue", delaySeconds), Foreground = normal };
        var earlier = new MenuItem { Header = viewModel.L("SubtitleDelayEarlier"), Foreground = normal };
        earlier.Click += (_, _) => viewModel.ShiftSubtitleDelayCommand.Execute(-500);
        var later = new MenuItem { Header = viewModel.L("SubtitleDelayLater"), Foreground = normal };
        later.Click += (_, _) => viewModel.ShiftSubtitleDelayCommand.Execute(500);
        var reset = new MenuItem { Header = viewModel.L("SubtitleDelayReset"), Foreground = normal };
        // 走 VM 命令而非直接改服务，确保 SubtitleDelayText / StatusText 同步刷新
        reset.Click += (_, _) => viewModel.ShiftSubtitleDelayCommand.Execute(-viewModel.PlaybackService.SubtitleDelayMs);
        delayRoot.Items.Add(earlier);
        delayRoot.Items.Add(later);
        delayRoot.Items.Add(Divider());
        delayRoot.Items.Add(reset);
        target.Add(delayRoot);

        target.Add(Divider());

        // 第二条字幕：独立叠加层，可与主字幕同时显示（双语对照）
        var dualRoot = new MenuItem { Header = viewModel.L("SecondarySubtitleLabel"), Foreground = normal };
        var loadSecond = new MenuItem { Header = viewModel.L("LoadSecondarySubtitle"), Foreground = normal };
        loadSecond.Click += (_, _) => viewModel.LoadSecondarySubtitleCommand.Execute(null);
        dualRoot.Items.Add(loadSecond);

        var toggleSecond = new MenuItem
        {
            Header = viewModel.L("DualSubtitleToggle"),
            IsCheckable = true,
            IsChecked = viewModel.IsSecondarySubtitleOn && viewModel.HasSecondarySubtitle,
            IsEnabled = viewModel.HasSecondarySubtitle,
            Foreground = viewModel.HasSecondarySubtitle ? normal : dim
        };
        toggleSecond.Click += (_, _) => viewModel.ToggleSecondarySubtitleCommand.Execute(null);
        dualRoot.Items.Add(toggleSecond);

        var clearSecond = new MenuItem
        {
            Header = viewModel.L("ClearSecondarySubtitle"),
            IsEnabled = viewModel.HasSecondarySubtitle,
            Foreground = viewModel.HasSecondarySubtitle ? normal : dim
        };
        clearSecond.Click += (_, _) => viewModel.ClearSecondarySubtitleCommand.Execute(null);
        dualRoot.Items.Add(clearSecond);

        if (viewModel.HasSecondarySubtitle)
            dualRoot.Items.Add(new MenuItem { Header = viewModel.SecondarySubtitleName, IsEnabled = false, Foreground = dim });

        target.Add(dualRoot);
    }

    // ===== 全屏浮层控制条：鼠标贴到屏幕底部才浮出，离开后自动收起 =====

    private void FullscreenBar_MouseEnter(object sender, MouseEventArgs e) => ShowFullscreenBar();

    /// <summary>
    /// 全局钩子里的鼠标移动。只在「真全屏 + 前台是本窗口 + 落在底部热区」时才干活，
    /// 其余情况立刻返回：这是 WH_MOUSE_LL 回调，多做一次布局变换，全系统鼠标都会跟着钝。
    /// </summary>
    private void HandleFullscreenBarPointer(IntPtr lParam)
    {
        if (!isTrueFullscreen || !IsForegroundOurs())
            return;

        var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
        var local = PointFromScreen(new System.Windows.Point(data.Pt.X, data.Pt.Y));
        if (local.X < -1 || local.X > ActualWidth + 1)
            return;
        if (local.Y < ActualHeight - FullscreenBarHotZone || local.Y > ActualHeight + 2)
            return;

        ShowFullscreenBar();
    }

    private void ShowFullscreenBar()
    {
        if (!isTrueFullscreen)
            return;

        // 视频画面是 HwndHost，同窗口里的 WPF 元素会被整块盖住，所以控制条放在 Popup 里，
        // 用「相对视频区」的定位贴住底边——全屏时视频区就是整块屏幕。
        if (!FullscreenBarPopup.IsOpen)
        {
            var width = Math.Max(320, CenterArea.ActualWidth);
            var top = Math.Max(0, CenterArea.ActualHeight - FullscreenBarHeight);
            FullscreenBarPopup.PlacementTarget = CenterArea;
            FullscreenBarPopup.Placement = PlacementMode.Relative;
            FullscreenBarPopup.Width = width;
            FullscreenBarPopup.Height = FullscreenBarHeight;
            FullscreenBarPopup.HorizontalOffset = 0;
            FullscreenBarPopup.VerticalOffset = top;
            FullscreenBarPopup.IsOpen = true;
            fullscreenBarHandle = IntPtr.Zero;
       }

        // 鼠标在热区里连续移动时每帧都会进来，限一下频率，避免一直重置计时器
        var now = DateTime.UtcNow;
        if (fullscreenBarTimer is { IsEnabled: true } &&
            (now - lastFullscreenBarPoke).TotalMilliseconds < 120)
            return;
        lastFullscreenBarPoke = now;

        if (fullscreenBarTimer is null)
        {
            fullscreenBarTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(FullscreenBarHideDelayMs)
            };
            fullscreenBarTimer.Tick += FullscreenBarTimer_Tick;
        }
        fullscreenBarTimer.Stop();
        fullscreenBarTimer.Start();
    }

    private void FullscreenBarTimer_Tick(object? sender, EventArgs e)
    {
        if (!isTrueFullscreen || !IsForegroundOurs())
        {
            HideFullscreenBar();
            return;
        }

        // 光标还在底部热区（含控制条本身）就继续显示；离开后这一轮不再续期，直接收起
        if (GetCursorPos(out var cursor))
        {
            var local = PointFromScreen(new System.Windows.Point(cursor.X, cursor.Y));
            var inZone = local.X >= -1 && local.X <= ActualWidth + 1 &&
                         local.Y >= ActualHeight - FullscreenBarHotZone && local.Y <= ActualHeight + 2;
            if (inZone)
            {
                fullscreenBarTimer?.Start();
                return;
            }
        }

        HideFullscreenBar();
    }

    private void HideFullscreenBar()
    {
        fullscreenBarTimer?.Stop();
        if (FullscreenBarPopup.IsOpen)
        {
            FullscreenBarPopup.IsOpen = false;
            fullscreenBarHandle = IntPtr.Zero;
        }
    }

    /// <summary>前台窗口是不是「我们」——主窗口或浮层控制条自己（Popup 是独立顶层窗口）。</summary>
    private bool IsForegroundOurs()
    {
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero)
            return false;
        if (foreground == mainWindowHandle)
            return true;
        return foreground == GetFullscreenBarHandle();
    }

    private IntPtr GetFullscreenBarHandle()
    {
        if (fullscreenBarHandle == IntPtr.Zero && FullscreenBarPopup.IsOpen &&
            PresentationSource.FromVisual(FullscreenBar) is HwndSource source)
            fullscreenBarHandle = source.Handle;
        return fullscreenBarHandle;
    }

    /// <summary>点击/右键是否落在浮层控制条上（屏幕物理像素）——落在上面就不该当成点画面。</summary>
    private bool IsPointInsideFullscreenBar(int screenX, int screenY)
    {
        if (!FullscreenBarPopup.IsOpen || FullscreenBar.ActualWidth <= 0 || FullscreenBar.ActualHeight <= 0)
            return false;

        try
        {
            var origin = FullscreenBar.PointToScreen(new System.Windows.Point(0, 0));
            var dpi = VisualTreeHelper.GetDpi(this);
            var rect = new Rect(origin.X, origin.Y,
                FullscreenBar.ActualWidth * dpi.DpiScaleX,
                FullscreenBar.ActualHeight * dpi.DpiScaleY);
            return rect.Contains(screenX, screenY);
        }
        catch
        {
            return false;
        }
    }

    // ===== 播放右键菜单 =====

    /// <summary>
    /// 右键判定与双击同一套几何闸：libVLC 的 HwndHost 会吞掉原生右键消息，
    /// 只能从全局钩子补回来；同时必须排除设置/关于等本进程的其他窗口。
    /// </summary>
    private void HandleVideoRightClick(IntPtr lParam)
    {
        if (viewModel?.Scene is not (AppScene.Playing or AppScene.Fullscreen))
            return;

        try
        {
            if (!IsForegroundOurs())
                return;

            var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            if (IsPointInsideFullscreenBar(data.Pt.X, data.Pt.Y))
                return;

            var hitWnd = WindowFromPoint(new Point(data.Pt.X, data.Pt.Y));
            GetWindowThreadProcessId(hitWnd, out var hitPid);
            if (hitPid != (uint)Environment.ProcessId)
                return;

            var rootWnd = GetAncestor(hitWnd, GA_ROOT);
            var ownerWnd = GetAncestor(hitWnd, GA_ROOTOWNER);
            var isMainWindowHit =
                (rootWnd != IntPtr.Zero && rootWnd == mainWindowHandle) ||
                (ownerWnd != IntPtr.Zero && ownerWnd == mainWindowHandle);
            if (!isMainWindowHit)
                return;

            var cls = new StringBuilder(256);
            GetClassName(hitWnd, cls, cls.Capacity);
            var clsText = cls.ToString();
            var isVideoSurface =
                clsText.StartsWith("VLC video", StringComparison.OrdinalIgnoreCase) ||
                clsText.StartsWith("Static", StringComparison.OrdinalIgnoreCase);

            var videoRect = GetVideoSurfacePhysicalRect(mainWindowHandle);
            var inVideoRect = videoRect is { } vr && vr.Contains(data.Pt.X, data.Pt.Y);

            var local = PointFromScreen(new System.Windows.Point(data.Pt.X, data.Pt.Y));
            var center = CenterArea.TransformToAncestor(this)
                .TransformBounds(new Rect(0, 0, CenterArea.ActualWidth, CenterArea.ActualHeight));

            if (!(isVideoSurface || inVideoRect || center.Contains(local)))
                return;

            // 不能在钩子里立刻弹：这次右键消息随后还会被投递给窗口，
            // WPF 的 ContextMenu 会把它当成「点到菜单外面」，刚弹出就被关掉。
            // 延后一拍等消息走完再开。
            var openTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            openTimer.Tick += (_, _) =>
            {
                openTimer.Stop();
                ShowPlaybackMenu();
            };
            openTimer.Start();
        }
        catch (Exception ex)
        {
            LogDoubleClick($"RCLICK-ERROR {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void ShowPlaybackMenu()
    {
        if (viewModel is null)
            return;

        // 右键前若还挂着一次「单击暂停」的延迟判定，弹菜单的模态消息循环会让它到点执行，
        // 表现同样是「右键一开菜单就暂停/继续」。这里先取消。
        singleClickTimer?.Stop();

        var vm = viewModel;
        var normal = new SolidColorBrush(Color.FromRgb(200, 200, 200));
        var dim = new SolidColorBrush(Color.FromRgb(154, 154, 154));

        // 禁用占位行代替 Separator：全局 MenuItem 样式套到 Separator 上会抛类型不匹配异常
        static MenuItem Divider() => new() { IsEnabled = false, Height = 1, Margin = new Thickness(6, 3, 6, 3) };

        try
        {
            var menu = new ContextMenu
            {
                Background = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x3C, 0x3C, 0x3C)),
                Placement = PlacementMode.MousePoint,
                PlacementTarget = CenterArea,
                HasDropShadow = false,
                MinWidth = 190
            };

            // 全局 MenuItem 模板没有 ItemsPresenter（二级菜单渲染不出来），
            // 带子菜单的播放菜单必须换用支持子级的样式。
            if (TryFindResource("DarkSubmenuItem") is Style submenuItemStyle)
                menu.ItemContainerStyle = submenuItemStyle;

            MenuItem Item(string header, Action action)
            {
                var item = new MenuItem { Header = header, Foreground = normal };
                item.Click += (_, _) => action();
                return item;
            }

            menu.Items.Add(Item(vm.L("PlayPause"), () => vm.PlayPauseCommand.Execute(null)));
            menu.Items.Add(Item(vm.L("Prev"), () => vm.PreviousCommand.Execute(null)));
            menu.Items.Add(Item(vm.L("Next"), () => vm.NextCommand.Execute(null)));
            menu.Items.Add(Item(vm.L("Stop"), () => vm.StopCommand.Execute(null)));
            menu.Items.Add(Divider());

            void SeekBy(double delta)
            {
                var max = Math.Max(0, vm.SeekMaximum);
                var target = Math.Clamp(vm.TimeSeconds + delta, 0, max);
                vm.SeekCommand.Execute(target);
            }

            var back = Item(vm.L("SeekBack10"), () => SeekBy(-10));
            var forward = Item(vm.L("SeekForward30"), () => SeekBy(30));
            // 还没读到时长的媒体不让点，避免 Seek 到 0 之外
            if (vm.LengthSeconds <= 0)
            {
                back.IsEnabled = false;
                forward.IsEnabled = false;
                back.Foreground = dim;
                forward.Foreground = dim;
            }
            menu.Items.Add(back);
            menu.Items.Add(forward);

            // 倍速：与工具栏「倍速」按钮同一组值，勾选当前速率
            var rateRoot = new MenuItem { Header = vm.L("Rate"), Foreground = normal };
            foreach (var (label, value) in new (string, float)[]
                     { ("0.5×", 0.5f), ("0.75×", 0.75f), ("1.0×", 1f), ("1.25×", 1.25f), ("1.5×", 1.5f), ("2.0×", 2f) })
            {
                var rate = value;
                var rateItem = new MenuItem
                {
                    Header = label,
                    IsCheckable = true,
                    IsChecked = Math.Abs(vm.PlaybackRate - rate) < 0.001f,
                    Foreground = normal
                };
                rateItem.Click += (_, _) => vm.SetRateCommand.Execute(rate);
                rateRoot.Items.Add(rateItem);
            }
            menu.Items.Add(rateRoot);

            // 字幕 / 音频输出：复用控制条按钮的那两套构建逻辑，保证内容与勾选状态一致
            var subtitleRoot = new MenuItem { Header = vm.L("SubtitleMenu"), Foreground = normal };
            BuildSubtitleMenu(subtitleRoot.Items);
            menu.Items.Add(subtitleRoot);

            var audioRoot = new MenuItem { Header = vm.L("AudioOutput"), Foreground = normal };
            BuildAudioMenu(audioRoot.Items);
            menu.Items.Add(audioRoot);

            menu.Items.Add(Divider());

            var isFull = vm.IsFullscreen;
            menu.Items.Add(Item(vm.L(isFull ? "ExitFullscreen" : "Fullscreen"),
                () => vm.ToggleFullscreenCommand.Execute(null)));
            menu.Items.Add(Item(vm.L("Playlist"), () => vm.ToggleQueueCommand.Execute(null)));
            menu.Items.Add(Item(vm.L("Settings"), () => vm.OpenSettingsCommand.Execute(null)));

            menu.IsOpen = true;
       }
        catch (Exception ex)
        {
            AppLog.Write($"构建播放右键菜单失败：{ex}");
            StatusHint(vm.L("StatusMenuBuildFailed"));
        }
    }

    private void StatusHint(string text)
    {        if (viewModel is not null)
            viewModel.StatusText = text;
    }

    private void RateButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.ContextMenu is null)
            return;

        // 弹菜单失败不该连播放一起带走
        try
        {
            btn.ContextMenu.PlacementTarget = btn;
            btn.ContextMenu.IsOpen = true;
        }
        catch (Exception ex)
        {
            AppLog.Write($"打开倍速菜单失败：{ex}");
            StatusHint(viewModel?.L("StatusMenuBuildFailed") ?? string.Empty);
        }
    }

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || viewModel is null)
            return;

        try
        {
            BuildThemePopup(btn);
        }
        catch (Exception ex)
        {
            AppLog.Write($"构建主题菜单失败：{ex}");
            if (themePopup is { IsOpen: true }) themePopup.IsOpen = false;
            StatusHint(viewModel.L("StatusMenuBuildFailed"));
        }
    }

    private void BuildThemePopup(Button btn)
    {
        if (viewModel is null)
            return;

        // 15 色纯色块，5 列 × 3 行，无文字说明（与预览一致）。
        // 用 Popup 承载 UniformGrid，避开全局 MenuItem 样式（Separator 会崩、MenuItem 会加 16px 勾选列）。
        var hexes = viewModel.ThemeColorHexes;
        var names = viewModel.ThemeColorNames;
        var grid = new UniformGrid { Columns = 5, Margin = new Thickness(10) };
        for (var i = 0; i < hexes.Count; i++)
        {
            var index = i;
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hexes[i]));
            var selected = index == viewModel.SelectedThemeColorIndex;
            var swatch = new Border
            {
                Width = 26, Height = 26,
                Margin = new Thickness(4),
                CornerRadius = new CornerRadius(4),
                Background = brush,
                BorderBrush = new SolidColorBrush(selected ? Color.FromRgb(255, 255, 255) : Color.FromRgb(64, 64, 64)),
                BorderThickness = new Thickness(selected ? 2 : 1),
                Cursor = Cursors.Hand,
                ToolTip = names[i]
            };
            swatch.MouseLeftButtonUp += (_, _) =>
            {
                viewModel.SetThemeColorCommand.Execute(index);
                if (themePopup is { IsOpen: true }) themePopup.IsOpen = false;
            };
            grid.Children.Add(swatch);
        }

        var border = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(34, 34, 34)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(60, 60, 60)),
            BorderThickness = new Thickness(1),
            Child = grid
        };
        if (themePopup is { IsOpen: true })
        {
            themePopup.IsOpen = false;
            return;
        }
        themePopup = new Popup
        {
            PlacementTarget = btn,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            Child = border,
            AllowsTransparency = true
        };
        themePopup.IsOpen = true;
    }

    private void HelpButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || viewModel is null)
            return;

        var menu = new ContextMenu { PlacementTarget = btn, Background = new SolidColorBrush(Color.FromRgb(34, 34, 34)),
                                     BorderBrush = new SolidColorBrush(Color.FromRgb(60, 60, 60)) };
        var manualItem = new MenuItem { Header = viewModel.L("HelpManual"), Foreground = new SolidColorBrush(Color.FromRgb(200, 200, 200)) };
        manualItem.Click += (_, _) => viewModel.OpenHelpCommand.Execute(null);
        menu.Items.Add(manualItem);
        var aboutItem = new MenuItem { Header = viewModel.L("About"), Foreground = new SolidColorBrush(Color.FromRgb(200, 200, 200)) };
        aboutItem.Click += (_, _) => viewModel.OpenAboutCommand.Execute(null);
        menu.Items.Add(aboutItem);
        btn.ContextMenu = menu;
        menu.IsOpen = true;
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
        // 双保险：本机无可播内容且未投屏时不允许操作
        if (!viewModel.CanCast)
            return;

        // 投屏中：点击按钮直接停止投屏（含清空接收端），不再弹设备菜单
        if (viewModel.IsCasting)
        {
            viewModel.StopCastCommand.Execute(null);
            return;
        }

        void RebuildMenu(IReadOnlyList<DlanDevice>? devices = null)
        {
            CastMenu.Items.Clear();
            if (devices is null)
            {
                CastMenu.Items.Add(new MenuItem
                {
                    Header = viewModel.L("DiscoveringCast"),
                    IsEnabled = false,
                    Foreground = new SolidColorBrush(Color.FromRgb(154, 154, 154))
                });
            }
            else if (devices.Count == 0)
            {
                CastMenu.Items.Add(new MenuItem
                {
                    Header = viewModel.L("NoCastDevices"),
                    IsEnabled = false,
                    Foreground = new SolidColorBrush(Color.FromRgb(154, 154, 154))
                });
            }
            else
            {
                foreach (var device in devices)
                {
                    var item = new MenuItem { Header = $"{device.Name} ({device.IpAddress})", Tag = device };
                    item.Click += (_, _) => viewModel.CastToDeviceCommand.Execute(device);
                    CastMenu.Items.Add(item);
                }
            }
        }

        // 先给出占位提示，再做一次短窗口 SSDP 快速发现（约 3 秒），不阻塞 UI
        RebuildMenu();
        CastMenu.PlacementTarget = btn;
        CastMenu.IsOpen = true;

        // async void 里抛出的异常会直落 DispatcherUnhandledException → 弹"程序即将关闭"，
        // 而这里只是"没发现到设备"，绝不能因为这个结束播放。
        try
        {
            var targets = await viewModel.DiscoverCastDevicesAsync();
            RebuildMenu(targets);
        }
        catch (Exception ex)
        {
            AppLog.Write($"投屏设备发现失败（不影响播放）：{ex}");
            viewModel.StatusText = viewModel.L("StatusCastDiscoverFail", ex.Message);
            RebuildMenu(Array.Empty<DlanDevice>());
        }
    }

    private void AddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && viewModel is not null && viewModel.CanPlayAddress)
        {
            viewModel.PlayAddressCommand.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>地址栏三击选中整行文字：用 PreviewMouseDown 抢在 TextBox 默认多击选词之前。</summary>
    private void AddressBox_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is TextBox box && e.ChangedButton == MouseButton.Left && e.ClickCount >= 3)
        {
            box.SelectAll();
            e.Handled = true; // 阻止 TextBox 默认行为把全选改回选词
        }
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
        if (e.ChangedButton != MouseButton.Left)
            return;
        if (sender is not Slider slider)
            return;

        seeking = true;
        // IsMoveToPointEnabled 的类处理器已把 Value 设为点击位置，直接读取作为目标；
        // 拇指拖动路径则由 ValueChanged 持续更新，两者殊途同归。
        var max = Math.Max(0, slider.Maximum);
        pendingSeekSeconds = double.IsNaN(slider.Value) || double.IsInfinity(slider.Value)
            ? -1 : Math.Clamp(slider.Value, 0, max);
        if (viewModel is not null)
            viewModel.IsSeeking = true;
    }

    private void SeekSlider_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!seeking)
            return;

        var target = pendingSeekSeconds;
        seeking = false;
        pendingSeekSeconds = -1;

        // 先执行 Seek，再延迟复位 IsSeeking：libVLC 的 Seek 是异步的，
        // 立刻放开会让旧进度回调把 TimeSeconds 写回旧值，滑块再次弹回。
        if (viewModel is not null && target >= 0)
            viewModel.SeekCommand.Execute(target);

        seekRestoreTimer?.Stop();
        seekRestoreTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        seekRestoreTimer.Tick += (_, _) =>
        {
            seekRestoreTimer.Stop();
            if (viewModel is not null && !seeking)
                viewModel.IsSeeking = false;
        };
        seekRestoreTimer.Start();
    }

    private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // 拖动过程中只记录目标位置，松开后只 Seek 一次，避免频繁 Seek 与回调重入导致崩溃
        if (!seeking || sender is not Slider slider)
            return;
        if (double.IsNaN(slider.Value) || double.IsInfinity(slider.Value))
            return;
        var max = Math.Max(0, slider.Maximum);
        pendingSeekSeconds = Math.Clamp(slider.Value, 0, max);
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (viewModel is null || sender is not Slider slider)
            return;

        var value = (int)Math.Round(slider.Value);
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
