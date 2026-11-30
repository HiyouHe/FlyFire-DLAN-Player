using System.Reflection;

namespace FlyFire.DlanPlayer.Models;

/// <summary>
/// 应用版本号的唯一来源。发布脚本通过 -p:Version 注入程序集版本，
/// 标题栏 / 设置页 / 欢迎页 / 网络 User-Agent 均从这里读取，避免多处硬编码不一致。
/// </summary>
public static class AppVersion
{
    public static string Display { get; } = ReadDisplayVersion();

    private static string ReadDisplayVersion()
    {
        var raw = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (string.IsNullOrWhiteSpace(raw))
            return "0.0.0";

        // InformationalVersion 可能带 "+commit" 或预发布后缀，界面只显示 x.y.z
        var suffixIndex = raw.IndexOfAny(new[] { '+', '-' });
        return suffixIndex > 0 ? raw[..suffixIndex] : raw;
    }
}
