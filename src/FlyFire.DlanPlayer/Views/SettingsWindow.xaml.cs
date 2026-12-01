using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using FlyFire.DlanPlayer.Models;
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

        // 动态填充显卡适配器：第一项固定为"自动"，其余来自 DXGI 枚举
        if (GpuCombo is not null && viewModel is not null)
        {
            // 保留 XAML 里的"自动（由系统选择）"项（索引 0）
            foreach (var gpu in viewModel.GpuAdapters)
                GpuCombo.Items.Add(new ComboBoxItem { Content = gpu.Name });
        }
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button)
            DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
