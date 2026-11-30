using System.Windows;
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

        var collection = new ServiceCollection();
        collection.AddSingleton<IDlanDiscoveryService, DlanDiscoveryService>();
        collection.AddSingleton<IShareBrowseService, ShareBrowseService>();
        collection.AddSingleton<ILibVlcRuntimeService, LibVlcRuntimeService>();
        collection.AddSingleton<IPlaybackService, PlaybackService>();
        collection.AddSingleton<IFileDialogService, FileDialogService>();
        collection.AddSingleton<ICastService, CastService>();
        collection.AddSingleton<ICacheService, CacheService>();
        collection.AddSingleton<ISubtitleService, SubtitleService>();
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

    protected override void OnExit(ExitEventArgs e)
    {
        if (services is not null)
        {
            if (services.GetService<IPlaybackService>() is IDisposable playback)
                playback.Dispose();
            if (services.GetService<ISubtitleService>() is IDisposable subtitle)
                subtitle.Dispose();
            services.Dispose();
        }

        base.OnExit(e);
    }
}
