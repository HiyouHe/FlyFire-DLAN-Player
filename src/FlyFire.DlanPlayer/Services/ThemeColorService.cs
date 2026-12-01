using System.Windows;
using System.Windows.Media;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 主题色服务：15 色可选。资源字典中的画刷默认被 WPF 冻结（只读），无法改 Color，
/// 因此运行时用「替换整个画刷资源」的方式；XAML 侧以 DynamicResource 引用这些画刷，替换后即时刷新。
/// AccentDimBrush 由主色按 0.48 派生、AccentHoverBrush 保留 0x24 透明度。
/// </summary>
public sealed class ThemeColorService
{
    private static readonly (string Name, string Hex)[] Palette =
    [
        ("火焰橙", "#FF6B35"), ("中国红", "#E5484D"), ("樱桃粉", "#F2557A"),
        ("紫罗兰", "#A855F7"), ("靛蓝", "#6366F1"), ("蔚蓝", "#3B82F6"),
        ("天青", "#0EA5E9"), ("青碧", "#06B6D4"), ("翡翠绿", "#10B981"),
        ("青柠", "#84CC16"), ("琥珀黄", "#F59E0B"), ("金橙", "#FB923C"),
        ("薄荷", "#2DD4BF"), ("玫红", "#EC4899"), ("石墨白", "#D4D4D4")
    ];

    private readonly ISettingsService settings;

    public ThemeColorService(ISettingsService settings)
    {
        this.settings = settings;
    }

    public IReadOnlyList<string> Names => Palette.Select(p => p.Name).ToArray();

    public int SelectedIndex { get; private set; }

    /// <summary>按索引应用主题色并持久化。</summary>
    public void Apply(int index, bool save = true)
    {
        SelectedIndex = Math.Clamp(index, 0, Palette.Length - 1);
        var color = Parse(Palette[SelectedIndex].Hex);

        SetBrushColor("AccentBrush", color);
        SetBrushColor("AccentDimBrush", Color.FromArgb(0xFF,
            (byte)(color.R * 0.48), (byte)(color.G * 0.48), (byte)(color.B * 0.48)));
        SetBrushColor("AccentHoverBrush", Color.FromArgb(0x24, color.R, color.G, color.B));

        if (save)
        {
            settings.ThemeColor = SelectedIndex;
            settings.Save();
        }
    }

    /// <summary>从设置恢复主题色（不写盘）。</summary>
    public void Restore()
    {
        Apply(Math.Clamp(settings.ThemeColor, 0, Palette.Length - 1), save: false);
    }

    private static void SetBrushColor(string key, Color color)
    {
        var resources = Application.Current?.Resources;
        if (resources is null) return;
        // 资源字典里的画刷是冻结的只读对象，必须替换整个资源；新画刷不冻结以便后续再换。
        resources[key] = new SolidColorBrush(color);
    }

    private static Color Parse(string hex)
    {
        var s = hex.TrimStart('#');
        return Color.FromArgb(0xFF,
            Convert.ToByte(s[..2], 16), Convert.ToByte(s[2..4], 16), Convert.ToByte(s[4..6], 16));
    }
}
