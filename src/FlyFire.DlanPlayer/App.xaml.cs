using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using FlyFire.DlanPlayer.Services;
using FlyFire.DlanPlayer.ViewModels;
using FlyFire.DlanPlayer.Views;
using Microsoft.Extensions.DependencyInjection;

namespace FlyFire.DlanPlayer;

public partial class App : Application
{
    private ServiceProvider? services;

    public static App Instance => (App)Current;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 投屏共享进程（脱机供流）：主程序用这个参数拉起一个无窗口的自身副本，
        // 由它常驻监听 HTTP，主程序关掉之后电视仍能继续拉流播完整部片子。
        // 必须在单实例互斥体和任何窗口之前处理，否则会被当成"第二个主程序"转交掉。
        if (e.Args.Any(a => string.Equals(a, "--serve", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = ShareServerHost.Run();
            Shutdown(exitCode);
            return;
        }

        // 安装器调用：只做注册表接管（默认关联全部媒体格式）然后退出，不弹主窗口。
        // 必须在建窗口之前处理，否则安装向导会闪一下界面。
        if (e.Args.Any(a => string.Equals(a, "--register-defaults", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                var association = new FileAssociationService();
                // 安装器场景不弹系统「默认应用」页：装完直接结束，用户想改关联在程序里点「设置默认」即可
                var taken = association.TakeOverAll(openSettingsPage: false);
                // taken 只代表"此刻已经真正生效"的数量：Win10/11 的生效值由 UserChoice 决定，
                // 刚装好时通常是 0（主流格式还挂在系统媒体播放器上），不是失败，所以一律返回 0。
                AppLog.Write($"安装程序请求写入默认关联候选：当前实际生效 {taken} 个扩展名");
                Shutdown(0);
            }
            catch (Exception ex)
            {
                AppLog.Write($"接管默认关联失败：{ex.Message}");
                Shutdown(1);
            }
            return;
        }

        // 以前用 FirstOrDefault(File.Exists)：双击一个"最近使用"里已删除/已移走的文件时，
        // 路径在这一步就被丢掉，程序安静地打开欢迎页，用户完全不知道文件已经没了。
        // 现在保留第一个非开关参数，由界面去判断并明确提示"文件不存在或已被移动"。
        var startupPath = e.Args.FirstOrDefault(a => !a.StartsWith("-", StringComparison.Ordinal));

        // 单实例：双击媒体文件时 Windows 会再起一个进程，而两个实例会互删 libVLC 运行时目录
        // （先清空再解压），表现为"窗口开了却不播放"甚至把正在播的那个弄崩。
        // 已有实例在跑就把文件路径转交过去、激活它的窗口，自己直接退出。
        if (!SingleInstanceService.Acquire())
        {
            if (SingleInstanceService.TryForward(startupPath))
            {
                AppLog.Write($"已有实例在运行，已转交：{startupPath ?? "(无文件，仅激活窗口)"}");
                Shutdown(0);
                return;
            }

            // 转交不上（对方卡死/正在退出）就照常自己启动，不把用户堵在门外
            AppLog.Write("转交失败，按独立实例启动");
        }

        DispatcherUnhandledException += (_, args) =>
        {
            WriteCrashLog(args.Exception.ToString());

            // 只吞「可恢复」的异常：IO/取消/超时这类是设备掉线、网络抖动的常态，
            // 让进程继续跑对用户更有利。其余（空引用、状态破坏、DLL 缺失等）继续吞会变成
            // "界面还在但点什么都没反应"，比直接报错更难排查，所以放行让进程退出。
            var recoverable = args.Exception is IOException
                or OperationCanceledException
                or TimeoutException
                or UnauthorizedAccessException;

            if (recoverable)
            {
                args.Handled = true;
                return;
            }

            AppLog.Write($"未处理异常（致命）：{args.Exception.GetType().Name}");
            if (MainWindow is { IsLoaded: true } window)
            {
                MessageBox.Show(
                    window,
                    $"发生未预期的错误，程序即将关闭。\r\n\r\n{args.Exception.GetType().Name}: {args.Exception.Message}\r\n\r\n详细信息已写入 logs\\crash.log",
                    "FlyFire DLAN Player",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            args.Handled = false;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            WriteCrashLog(args.ExceptionObject?.ToString() ?? "未知非 UI 线程异常");

        // Task 里抛出的异常默认无人观察、静默消失（本工程有多处 _ = SomeAsync()）
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WriteCrashLog($"未观察的 Task 异常：{args.Exception}");
            args.SetObserved();
        };

        var collection = new ServiceCollection();
        collection.AddSingleton<IDlanDiscoveryService, DlanDiscoveryService>();
        collection.AddSingleton<IShareBrowseService, ShareBrowseService>();
        collection.AddSingleton<ILibVlcRuntimeService, LibVlcRuntimeService>();
        collection.AddSingleton<IPlaybackService, PlaybackService>();
        collection.AddSingleton<IFileDialogService, FileDialogService>();
        collection.AddSingleton<ICastService, CastService>();
        collection.AddSingleton<ICacheService, CacheService>();
        collection.AddSingleton<ISubtitleService, SubtitleService>();
        collection.AddSingleton<ISettingsService, SettingsService>();
        collection.AddSingleton<IGpuService, GpuService>();
        // 投屏共享走常驻的独立进程：主程序退出后电视还能继续播
        collection.AddSingleton<ILocalMediaShareService, RemoteMediaShareService>();
        collection.AddSingleton<IMediaPrepService, MediaPrepService>();
        collection.AddSingleton<IMediaSliceService, MediaSliceService>();
        collection.AddSingleton<IUrlMediaService, UrlMediaService>();
        collection.AddSingleton<IPlaylistService, PlaylistService>();
        collection.AddSingleton<IPlaybackHistoryService, PlaybackHistoryService>();
        collection.AddSingleton<ISecondarySubtitleService, SecondarySubtitleService>();
        collection.AddSingleton<IFileAssociationService, FileAssociationService>();
        collection.AddSingleton<ILocalizationService, LocalizationService>();
        collection.AddSingleton<IHtmlPageService, HtmlPageService>();
        collection.AddSingleton<ThemeColorService>();
        collection.AddSingleton<MainViewModel>();

        services = collection.BuildServiceProvider();

        // 每次启动登记一次「打开方式」候选：只写 HKCU，不动用户现有默认程序；
        // 是否抢占双击默认值由设置页「文件关联」里的按钮决定。
        try
        {
            services.GetRequiredService<IFileAssociationService>().Register();
        }
        catch (Exception ex)
        {
            AppLog.Write($"文件关联登记失败（不影响播放）：{ex.Message}");
        }

        var main = services.GetRequiredService<MainViewModel>();
        main.SettingsRequested += () =>
        {
            var settings = new SettingsWindow(main);
            settings.Owner = MainWindow;
            settings.ShowDialog();
        };
        main.AboutRequested += () =>
        {
            var about = new AboutWindow(main);
            about.Owner = MainWindow;
            about.ShowDialog();
        };
        main.HelpRequested += () =>
        {
            var help = new HelpWindow(
                services.GetRequiredService<IHtmlPageService>(),
                services.GetRequiredService<ILocalizationService>());
            help.Owner = MainWindow;
            help.Show();
        };

        var playerWindow = new MainWindow(
            services.GetRequiredService<IHtmlPageService>(),
            services.GetRequiredService<ILocalizationService>())
        {
            DataContext = main
        };
        MainWindow = playerWindow;
        MainWindow.Show();
        MainWindow.Activate();

        // Windows 前台锁定会拒绝后台进程抢前台：从资源管理器双击 exe 时，光靠 Show()
        // 窗口会显示在 Explorer 后面。用 Win32 激活兜底 + 短暂置顶 300ms，之后恢复普通 Z 序。
        BringToFront(MainWindow);
        playerWindow.StartupTopmostActive = true;
        MainWindow.Topmost = true;
        var activateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        activateTimer.Tick += (_, _) =>
        {
            activateTimer.Stop();
            // 若这 300ms 内已进入真全屏，置顶由全屏逻辑接管，不要在这里错误恢复
            if (!main.IsFullscreen)
                playerWindow.ClearStartupTopmost();
            else
                playerWindow.StartupTopmostActive = false;
            MainWindow.Activate();
        };
        activateTimer.Start();

        // 后续实例（双击另一个文件）会通过管道把路径转交过来：先开播，再把窗口提到前面，
        // 这样用户看到的是已经在放的画面，而不是一个停在欢迎页的窗口。
        // 管道监听跑在线程池上，不能在那里碰任何 DispatcherObject（Application/MainWindow 都是），
        // 否则拿到的是"另一个线程拥有该对象"——这里先在 UI 线程把 Dispatcher 取好再交出去。
        var uiDispatcher = MainWindow.Dispatcher;
        SingleInstanceService.StartServer(path =>
        {
            uiDispatcher.BeginInvoke(
                new Action(async () =>
                {
                    if (!string.IsNullOrWhiteSpace(path))
                        await main.OpenPathAsync(path);

                    if (MainWindow is { } window)
                    {
                        if (window.WindowState == WindowState.Minimized)
                            window.WindowState = WindowState.Normal;
                        BringToFront(window);
                    }
                }),
                DispatcherPriority.Background);
        });

        // 双击媒体文件时 Windows 会把路径作为第一个参数传进来；libVLC 可能还在下载，
        // 这里先交给 VM 排队，内核就绪后自动开播（VM 内部处理等待）。
        if (!string.IsNullOrWhiteSpace(startupPath))
        {
            var dispatcher = MainWindow.Dispatcher;
            dispatcher.BeginInvoke(
                new Action(async () => await main.OpenPathAsync(startupPath)),
                DispatcherPriority.Background);
        }
    }

    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr processId);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    /// <summary>附加到前台线程输入队列后激活窗口，绕过 Windows 前台锁定。</summary>
    private static void BringToFront(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        ShowWindow(handle, 5); // SW_SHOW
        var foreground = GetForegroundWindow();
        var ownThread = GetWindowThreadProcessId(handle, IntPtr.Zero);
        var foregroundThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, IntPtr.Zero);
        var attach = foregroundThread != 0 && foregroundThread != ownThread;

        if (attach)
            AttachThreadInput(ownThread, foregroundThread, true);
        try
        {
            SetForegroundWindow(handle);
            BringWindowToTop(handle);
        }
        finally
        {
            if (attach)
                AttachThreadInput(ownThread, foregroundThread, false);
        }
    }

    private static void WriteCrashLog(string text)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FlyFire DLAN Player", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "crash.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}{Environment.NewLine}{text}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // 日志失败不影响退出
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (services is not null)
        {
            // 退出前把断点强制落盘，避免异常关机时丢进度
            services.GetService<IPlaybackHistoryService>()?.Flush();
            if (services.GetService<IPlaybackService>() is IDisposable playback)
                playback.Dispose();
            if (services.GetService<ISubtitleService>() is IDisposable subtitle)
                subtitle.Dispose();
            if (services.GetService<ILocalMediaShareService>() is IDisposable share)
                share.Dispose();
            services.Dispose();
        }

        base.OnExit(e);
    }
}
