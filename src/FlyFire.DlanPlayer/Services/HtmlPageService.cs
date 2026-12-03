using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FlyFire.DlanPlayer.Models;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 欢迎页 / 说明书的 HTML 生成：样式与结构固定，文案按当前语言从本地化字典填充，
/// 版本号统一读 AppVersion.Display。WebBrowser 使用 IE 内核，故只保留 IE 兼容的表格布局。
/// </summary>
public interface IHtmlPageService
{
    /// <summary>生成欢迎页 HTML（Logo 以 data URI 内联，用于无文件基址的兜底渲染）。</summary>
    string BuildWelcomeHtml();

    string BuildHelpHtml();

    /// <summary>
    /// 把欢迎页写到磁盘（Logo 走相对路径 Assets/Logo.png），返回可供 Navigate 的文件路径。
    /// 失败返回 null，调用方回退到 NavigateToString。
    /// </summary>
    string? WriteWelcomePage();
}

public sealed class HtmlPageService : IHtmlPageService
{
    private static readonly Regex Token =
        new(@"\{\{([A-Za-z0-9_]+)\}\}", RegexOptions.Compiled);

    private readonly ILocalizationService loc;

    public HtmlPageService(ILocalizationService localization) => loc = localization;

    public string BuildWelcomeHtml() => Render(WelcomeTemplate, inlineLogo: true);

    public string BuildHelpHtml() => Render(HelpTemplate, inlineLogo: true);

    /// <summary>
    /// 欢迎页落盘目录：%LOCALAPPDATA%\FlyFire DLAN Player\pages。
    /// 按语言各留一个文件（welcome-zh-CN.html），避免 WebBrowser 按 URL 缓存旧页面。
    /// </summary>
    private static readonly string PageDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FlyFire DLAN Player", "pages");

    public string? WriteWelcomePage()
    {
        try
        {
            var assetsDir = Path.Combine(PageDir, "Assets");
            Directory.CreateDirectory(assetsDir);

            // Logo 复制到页面同级目录，页面里用相对路径引用，任何 IE 模式都能加载
            var logoSource = Path.Combine(AppContext.BaseDirectory, "Assets", "Logo.png");
            var logoTarget = Path.Combine(assetsDir, "Logo.png");
            if (File.Exists(logoSource))
            {
                var outdated = !File.Exists(logoTarget) ||
                               new FileInfo(logoSource).LastWriteTimeUtc > new FileInfo(logoTarget).LastWriteTimeUtc;
                if (outdated)
                    File.Copy(logoSource, logoTarget, true);
            }

            var page = Path.Combine(PageDir, $"welcome-{loc.Language}.html");
            File.WriteAllText(page, Render(WelcomeTemplate, inlineLogo: false), new UTF8Encoding(true));
            return page;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 欢迎页中央 Logo 的 data URI。
    /// 页面由 NavigateToString 加载，文档没有基址，相对路径 Assets/Logo.png 一定取不到图，
    /// 切换语言重建页面后就会显示成「破图 + alt 文字」；所以这里把 Logo 缩到 256px 内联进 HTML。
    /// 原图 1024×1024 / 约 900KB，直接内联会让 HTML 膨胀到 1MB 以上，缩到 256 后约 60KB。
    /// </summary>
    private static readonly Lazy<string> LogoDataUri = new(BuildLogoDataUri, LazyThreadSafetyMode.ExecutionAndPublication);

    private static string BuildLogoDataUri()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Logo.png");
            if (!File.Exists(path))
                return TransparentPixel;

            var decoder = new PngBitmapDecoder(
                new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames.FirstOrDefault();
            if (frame is null)
                return TransparentPixel;

            BitmapSource source = frame;
            var longest = Math.Max(frame.PixelWidth, frame.PixelHeight);
            if (longest > 256)
            {
                var scale = 256.0 / longest;
                source = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
            }

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var buffer = new MemoryStream();
            encoder.Save(buffer);
            return "data:image/png;base64," + Convert.ToBase64String(buffer.ToArray());
        }
        catch
        {
            // 读图失败时退回透明像素：宁可没有 Logo，也不要在页面里留破图图标
            return TransparentPixel;
        }
    }

    /// <summary>1×1 透明 GIF：图片加载失败时用它占位，避免 IE 显示破图标记。</summary>
    private const string TransparentPixel = "data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7";

    private string Render(string template, bool inlineLogo) => Token.Replace(template, match =>
    {
        var key = match.Groups[1].Value;
        return key switch
        {
            "Version" => AppVersion.Display,
            "LangCode" => loc.Language,
            "Dir" => loc.IsRightToLeft ? "rtl" : "ltr",
            // 落盘页面用相对路径（有文件基址）；NavigateToString 没有基址，只能用内联 data URI
            "LogoSrc" => inlineLogo ? LogoDataUri.Value : "Assets/Logo.png",
            _ => loc.Get(key)
        };
    });

    private const string WelcomeTemplate = """
<!DOCTYPE html>
<html lang="{{LangCode}}" dir="{{Dir}}">
<head>
<meta http-equiv="Content-Type" content="text/html; charset=utf-8">
<meta http-equiv="X-UA-Compatible" content="IE=edge">
<title>{{WelcomeTitle}}</title>
<style>
  html, body { height: 100%; margin: 0; padding: 0; }
  body { background:#050505; color:#E8E8E8; font-family:"Microsoft YaHei","Segoe UI",sans-serif; }
  table.page { width:100%; height:100%; border-collapse:collapse; }
  td.cell { vertical-align:middle; text-align:center; }
  .logo { width:128px; height:128px; border:0; }
  h1 { font-size:22px; font-weight:500; letter-spacing:1px; margin:14px 0 8px; }
  p { color:#9A9A9A; margin:0; font-size:13px; }
  .ver { position:absolute; bottom:16px; width:100%; text-align:center; color:#6A6A6A; font-size:11px; }
</style>
</head>
<body>
  <table class="page"><tr><td class="cell">
    <div>
      <img class="logo" src="{{LogoSrc}}" alt="FlyFire DLAN Player">
      <h1>{{WelcomeTitle}}</h1>
      <p>{{WelcomeSubtitle}}</p>
    </div>
  </td></tr></table>
  <div class="ver">{{AppTitle}} · Ver：{{Version}}</div>
</body>
</html>
""";

    private const string HelpTemplate = """
<!DOCTYPE html>
<html lang="{{LangCode}}" dir="{{Dir}}">
<head>
<meta http-equiv="Content-Type" content="text/html; charset=utf-8">
<meta http-equiv="X-UA-Compatible" content="IE=edge">
<title>{{HelpTitle}}</title>
<style>
  html,body{margin:0;padding:0;}
  body{background:#050505;color:#E8E8E8;font-family:"Microsoft YaHei","Segoe UI",sans-serif;font-size:13px;line-height:1.75;}
  a{color:#FF6B35;text-decoration:none;}
  table.layout{width:100%;border-collapse:collapse;}
  td.toc{width:210px;vertical-align:top;background:#0E0E0E;border-right:1px solid #262626;padding:24px 14px;}
  td.main{vertical-align:top;padding:28px 34px 60px 34px;}
  .brand{font-size:17px;color:#FF6B35;margin:0 0 4px 0;}
  .brand-sub{font-size:11px;color:#6A6A6A;margin:0 0 20px 0;}
  .toc-title{font-size:11px;color:#6A6A6A;letter-spacing:1px;margin:0 0 10px 6px;}
  .toc a{display:block;padding:6px 10px;color:#9A9A9A;font-size:12px;border-left:2px solid transparent;}
  .toc a:hover{color:#E8E8E8;background:#171717;border-left-color:#FF6B35;text-decoration:none;}
  h1{font-size:24px;font-weight:500;margin:0 0 6px 0;}
  .lead{color:#9A9A9A;font-size:13px;margin:0 0 8px 0;}
  .ver{color:#6A6A6A;font-size:11px;margin:0 0 30px 0;}
  h2{font-size:16px;font-weight:500;color:#FF6B35;border-bottom:1px solid #262626;padding-bottom:8px;margin:34px 0 14px 0;}
  h3{font-size:13px;font-weight:600;color:#D8D8D8;margin:20px 0 8px 0;}
  p{margin:0 0 10px 0;}
  ul,ol{margin:0 0 12px 0;padding-left:22px;}
  li{margin:4px 0;}
  .note{background:#141414;border-left:3px solid #FF6B35;padding:10px 14px;margin:12px 0;color:#B8B8B8;}
  .warn{background:#1A1410;border-left:3px solid #C8782E;padding:10px 14px;margin:12px 0;color:#C8B8A8;}
  code{background:#1A1A1A;color:#FFB27A;padding:1px 5px;font-size:12px;}
  pre{background:#101010;border:1px solid #262626;padding:12px 14px;overflow:auto;color:#B8D8B8;font-size:12px;line-height:1.6;}
  table.kv{border-collapse:collapse;margin:10px 0 14px 0;width:100%;max-width:760px;}
  table.kv td{border:1px solid #262626;padding:7px 11px;vertical-align:top;font-size:12px;}
  table.kv td.k{width:150px;color:#FFB27A;background:#111;}
  .footer{margin-top:40px;padding-top:16px;border-top:1px solid #262626;color:#6A6A6A;font-size:11px;}
</style>
</head>
<body>
<table class="layout"><tr>
<td class="toc">
  <p class="brand">FlyFire 飞火</p>
  <p class="brand-sub">{{HelpBrandSub}}</p>
  <p class="toc-title">{{HelpToc}}</p>
  <a href="#s1">{{HelpS1}}</a>
  <a href="#s2">{{HelpS2}}</a>
  <a href="#s3">{{HelpS3}}</a>
  <a href="#s4">{{HelpS4}}</a>
  <a href="#s5">{{HelpS5}}</a>
  <a href="#s6">{{HelpS6}}</a>
  <a href="#s7">{{HelpS7}}</a>
  <a href="#s8">{{HelpS8}}</a>
  <a href="#s9">{{HelpS9}}</a>
  <a href="#s10">{{HelpS10}}</a>
  <a href="#s11">{{HelpS11}}</a>
  <a href="#s12">{{HelpS12}}</a>
</td>
<td class="main">

<h1>{{HelpHeading}}</h1>
<p class="lead">{{HelpLead}}</p>
<p class="ver">{{AppTitle}} · Ver：{{Version}}</p>

<h2 id="s1">{{HelpS1}}</h2>
<ol>
  <li>{{HelpS1L1}}</li>
  <li>{{HelpS1L2}}</li>
  <li>{{HelpS1L3}}</li>
</ol>
<div class="warn">{{HelpS1Warn}}</div>

<h2 id="s2">{{HelpS2}}</h2>
<table class="kv">
  <tr><td class="k">{{HelpS2K1}}</td><td>{{HelpS2V1}}</td></tr>
  <tr><td class="k">{{HelpS2K2}}</td><td>{{HelpS2V2}}</td></tr>
  <tr><td class="k">{{HelpS2K3}}</td><td>{{HelpS2V3}}</td></tr>
  <tr><td class="k">{{HelpS2K4}}</td><td>{{HelpS2V4}}</td></tr>
  <tr><td class="k">{{HelpS2K5}}</td><td>{{HelpS2V5}}</td></tr>
</table>

<h2 id="s3">{{HelpS3}}</h2>
<h3>{{HelpS3Sub1}}</h3>
<ul>
  <li>{{HelpS3L1}}</li>
  <li>{{HelpS3L2}}</li>
</ul>
<h3>{{HelpS3Sub2}}</h3>
<ul>
  <li>{{HelpS3L3}}</li>
  <li>{{HelpS3L4}}</li>
  <li>{{HelpS3L5}}</li>
  <li>{{HelpS3L6}}</li>
</ul>

<h2 id="s4">{{HelpS4}}</h2>
<table class="kv">
  <tr><td class="k">{{HelpS4K1}}</td><td>{{HelpS4V1}}</td></tr>
  <tr><td class="k">{{HelpS4K2}}</td><td>{{HelpS4V2}}</td></tr>
  <tr><td class="k">{{HelpS4K3}}</td><td>{{HelpS4V3}}</td></tr>
  <tr><td class="k">{{HelpS4K4}}</td><td>{{HelpS4V4}}</td></tr>
  <tr><td class="k">{{HelpS4K5}}</td><td>{{HelpS4V5}}</td></tr>
  <tr><td class="k">{{HelpS4K6}}</td><td>{{HelpS4V6}}</td></tr>
  <tr><td class="k">{{HelpS4K7}}</td><td>{{HelpS4V7}}</td></tr>
</table>
<p>{{HelpS4P}}</p>

<h2 id="s5">{{HelpS5}}</h2>
<h3>{{HelpS5Sub1}}</h3>
<ol>
  <li>{{HelpS5L1}}</li>
  <li>{{HelpS5L2}}</li>
  <li>{{HelpS5L3}}</li>
  <li>{{HelpS5L4}}</li>
</ol>
<h3>{{HelpS5Sub2}}</h3>
<ul>
  <li>{{HelpS5L5}}</li>
  <li>{{HelpS5L6}}</li>
  <li>{{HelpS5L7}}</li>
</ul>
<div class="note">{{HelpS5Note}}</div>

<h2 id="s6">{{HelpS6}}</h2>
<ul>
  <li>{{HelpS6L1}}</li>
  <li>{{HelpS6L2}}</li>
  <li>{{HelpS6L3}}</li>
  <li>{{HelpS6L4}}</li>
</ul>
<div class="warn">{{HelpS6Warn}}</div>

<h2 id="s7">{{HelpS7}}</h2>
<ul>
  <li>{{HelpS7L1}}</li>
  <li>{{HelpS7L2}}</li>
  <li>{{HelpS7L3}}</li>
</ul>

<h2 id="s8">{{HelpS8}}</h2>
<ul>
  <li>{{HelpS8L1}}</li>
  <li>{{HelpS8L2}}</li>
  <li>{{HelpS8L3}}</li>
</ul>

<h2 id="s9">{{HelpS9}}</h2>
<ul>
  <li>{{HelpS9L1}}</li>
  <li>{{HelpS9L2}}</li>
  <li>{{HelpS9L3}}</li>
</ul>

<h2 id="s10">{{HelpS10}}</h2>
<table class="kv">
  <tr><td class="k">{{HelpS10K1}}</td><td>{{HelpS10V1}}</td></tr>
  <tr><td class="k">{{HelpS10K2}}</td><td>{{HelpS10V2}}</td></tr>
  <tr><td class="k">{{HelpS10K3}}</td><td>{{HelpS10V3}}</td></tr>
  <tr><td class="k">{{HelpS10K4}}</td><td>{{HelpS10V4}}</td></tr>
  <tr><td class="k">{{HelpS10K5}}</td><td>{{HelpS10V5}}</td></tr>
</table>
<p>{{HelpS10P}}</p>

<h2 id="s11">{{HelpS11}}</h2>
<h3>{{HelpS11Sub1}}</h3>
<ul>
  <li>{{HelpS11L1}}</li>
  <li>{{HelpS11L2}}</li>
</ul>
<pre>New-NetFirewallRule -DisplayName "FlyFire - Allow LAN device responses (192.168/16)" `
  -Direction Inbound -Action Allow -Protocol UDP -RemoteAddress 192.168.0.0/16 -Profile Any
New-NetFirewallRule -DisplayName "FlyFire - Allow access to LAN devices (192.168/16)" `
  -Direction Outbound -Action Allow -Protocol TCP -RemoteAddress 192.168.0.0/16 -Profile Any</pre>
<h3>{{HelpS11Sub2}}</h3>
<pre>New-NetFirewallRule -DisplayName "FlyFire - Local file cast HTTP sharing" `
  -Direction Inbound -Action Allow -Protocol TCP -LocalPort 49152-65535 -RemoteAddress 192.168.0.0/16 -Profile Private</pre>
<h3>{{HelpS11Sub3}}</h3>
<p>{{HelpS11P1}}</p>
<h3>{{HelpS11Sub4}}</h3>
<p>{{HelpS11P2}}</p>

<h2 id="s12">{{HelpS12}}</h2>
<p><strong>{{HelpHeading}}</strong></p>
<p>{{HelpS12P1}}</p>
<p class="footer">{{HelpFooter}} · Ver：{{Version}}</p>

</td></tr></table>
</body>
</html>
""";
}
