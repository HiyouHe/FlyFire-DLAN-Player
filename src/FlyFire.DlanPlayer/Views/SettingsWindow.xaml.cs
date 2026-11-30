using System.Windows;
using FlyFire.DlanPlayer.ViewModels;

namespace FlyFire.DlanPlayer.Views;

public partial class SettingsWindow : Window
{
    public SettingsWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
