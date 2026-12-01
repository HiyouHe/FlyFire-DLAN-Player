namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 界面本地化：支持简中/英/德/法/西/阿/日/韩/繁中，默认跟随系统。
/// 静态文案以 DynamicResource 键注入 Application.Resources；动态文案用 Get(key, args) 格式化。
/// </summary>
public interface ILocalizationService
{
    /// <summary>当前语言代码（zh-CN/en/de/fr/es/ar/ja/ko/zh-TW）。</summary>
    string Language { get; }

    /// <summary>当前语言是否为从右到左（阿拉伯文）。</summary>
    bool IsRightToLeft { get; }

    /// <summary>可选语言代码列表（auto + 9 种）。</summary>
    IReadOnlyList<string> SupportedLanguages { get; }

    /// <summary>语言的本地显示名。</summary>
    string GetDisplayName(string code);

    /// <summary>按当前语言取文案，支持 {0} 占位符格式化。</summary>
    string Get(string key, params object[] args);

    /// <summary>切换语言并立即刷新界面与持久化；code 可为 auto（跟随系统）。</summary>
    void SetLanguage(string code);

    /// <summary>语言切换时触发，供 VM 重算所有动态文案。</summary>
    event Action? LanguageChanged;
}
