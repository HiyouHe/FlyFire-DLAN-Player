using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace FlyFire.DlanPlayer.Converters;

/// <summary>
/// 把解码模式代码转成本地化显示名。文案取自 Application.Resources
/// （由 LocalizationService.ApplyToResources 注入），切换语言后随绑定刷新重新取值。
/// </summary>
public sealed class DecodeModeNameConverter : IValueConverter
{
    private static readonly Dictionary<string, string> KeyMap = new()
    {
        ["auto"] = "DecodeAuto",
        ["d3d11va"] = "DecodeD3D11",
        ["dxva2"] = "DecodeDXVA2",
        ["none"] = "DecodeSoftware"
    };

    private static readonly Dictionary<string, string> Fallback = new()
    {
        ["auto"] = "自动（推荐）",
        ["d3d11va"] = "硬件解码 D3D11VA",
        ["dxva2"] = "硬件解码 DXVA2",
        ["none"] = "软件解码"
    };

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var code = value?.ToString() ?? "auto";
        if (KeyMap.TryGetValue(code, out var key))
        {
            var text = Application.Current?.TryFindResource(key) as string;
            if (!string.IsNullOrEmpty(text)) return text;
        }
        return Fallback.TryGetValue(code, out var fallback) ? fallback : code;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
