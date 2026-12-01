using System.IO;
using System.Windows;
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

        DispatcherUnhandledException += (_, args) =>
        {
            WriteCrashLog(args.Exception.ToString());
            args.Handled = true; // 记录后尽量不让 UI 线程异常直接终止进程
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            WriteCrashLog(args.ExceptionObject?.ToString() ?? "未知非 UI 线程异常");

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
        collection.AddSingleton<ILocalMediaShareService, LocalMediaShareService>();
        collection.AddSingleton<IMediaSliceService, MediaSliceService>();
        collection.AddSingleton<IUrlMediaService, UrlMediaService>();
        collection.AddSingleton<IPlaylistService, PlaylistService>();
        collection.AddSingleton<MainViewModel>();

        services = collection.BuildServiceProvider();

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

        MainWindow = new MainWindow { DataContext = main };
        MainWindow.Show();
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
