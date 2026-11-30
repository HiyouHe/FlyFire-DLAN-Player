using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using FlyFire.DlanPlayer.ViewModels;

namespace FlyFire.DlanPlayer.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        var logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Logo.png");
        if (File.Exists(logoPath))
            TitleLogo.Source = new BitmapImage(new Uri(logoPath));
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button)
            DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
