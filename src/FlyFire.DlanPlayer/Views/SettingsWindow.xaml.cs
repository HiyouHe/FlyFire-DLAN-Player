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

        var logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Logo.png");
        if (File.Exists(logoPath))
            TitleLogo.Source = new BitmapImage(new Uri(logoPath));

        // 先动态填充显卡适配器，再设 DataContext：
        // 否则 SelectedIndex 绑定在 Items 只有 1 项时写入源值（如 2）会越界失败，且不会重新求值。
        // 保留 XAML 里的"自动（由系统选择）"项（索引 0）
        if (GpuCombo is not null && viewModel is not null)
        {
            foreach (var gpu in viewModel.GpuAdapters)
                GpuCombo.Items.Add(new ComboBoxItem { Content = gpu.Name });
        }

        DataContext = viewModel;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button)
            DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
