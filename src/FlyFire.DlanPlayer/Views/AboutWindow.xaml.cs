using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlyFire.DlanPlayer.ViewModels;

namespace FlyFire.DlanPlayer.Views;

public partial class AboutWindow : Window
{
    public AboutWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button)
            DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
