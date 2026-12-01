using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FlyFire.DlanPlayer.Services;

namespace FlyFire.DlanPlayer.Views;

public partial class HelpWindow : Window
{
    private readonly IHtmlPageService htmlPageService;
    private readonly ILocalizationService localizationService;

    public HelpWindow(IHtmlPageService htmlPageService, ILocalizationService localizationService)
    {
        this.htmlPageService = htmlPageService;
        this.localizationService = localizationService;
        InitializeComponent();
        localizationService.LanguageChanged += RefreshHelpPage;
        Closed += (_, _) => localizationService.LanguageChanged -= RefreshHelpPage;
    }

    private void HelpWindow_Loaded(object sender, RoutedEventArgs e) => RefreshHelpPage();

    /// <summary>说明书按当前语言重新生成 HTML，语言切换时即时刷新已打开的窗口。</summary>
    private void RefreshHelpPage()
    {
        var dispatcher = Dispatcher;
        if (dispatcher.CheckAccess())
            HelpBrowser.NavigateToString(htmlPageService.BuildHelpHtml());
        else
            dispatcher.BeginInvoke(new Action(() =>
                HelpBrowser.NavigateToString(htmlPageService.BuildHelpHtml())));
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not Button)
            DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
