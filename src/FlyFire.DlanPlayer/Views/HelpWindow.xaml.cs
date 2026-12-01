using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FlyFire.DlanPlayer.Views;

public partial class HelpWindow : Window
{
    public HelpWindow()
    {
        InitializeComponent();
    }

    private void HelpWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Help.htm");
        if (File.Exists(path))
            HelpBrowser.Navigate(new Uri(path));
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button)
            DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
