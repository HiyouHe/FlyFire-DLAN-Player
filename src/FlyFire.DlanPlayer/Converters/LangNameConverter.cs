using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace FlyFire.DlanPlayer.Converters;

/// <summary>把语言代码转成本地显示名（与 LocalizationService.DisplayNames 顺序一致）；auto 显示为「跟随系统」。</summary>
public sealed class LangNameConverter : IValueConverter
{
    private static readonly Dictionary<string, string> Names = new()
    {
        ["auto"] = "跟随系统（默认）",
        ["zh-CN"] = "简体中文",
        ["en"] = "English",
        ["de"] = "Deutsch",
        ["fr"] = "Français",
        ["es"] = "Español",
        ["ar"] = "العربية",
        ["ja"] = "日本語",
        ["ko"] = "한국어",
        ["zh-TW"] = "繁體中文"
    };

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var code = value?.ToString() ?? "auto";
        if (code == "auto")
        {
            var localized = Application.Current?.TryFindResource("FollowSystem") as string;
            return string.IsNullOrEmpty(localized) ? Names["auto"] : localized;
        }
        return Names.TryGetValue(code, out var name) ? name : code;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
