using System;
using System.IO;

// 测试用「假依赖安装器」：只把收到的参数追加到日志，然后以退出码 0 结束。
// 用途：在不重装 .NET / VC++ 的前提下，验证安装包把正确的静默参数传给了依赖安装器。
public static class DummyInstaller
{
    public static int Main(string[] args)
    {
        var log = @"D:\FlyFire DLAN Player\installer\redist-test\args.log";
        File.AppendAllText(log, "ARGS: " + string.Join(" ", args) + Environment.NewLine);
        return 0;
    }
}
