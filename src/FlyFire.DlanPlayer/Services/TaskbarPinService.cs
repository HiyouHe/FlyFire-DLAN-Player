using System.IO;
using System.Reflection;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 把程序图标固定到任务栏。
///
/// Win10 1703 及更早，shell 里还有 taskbarpin 动词，调用一次就能静默钉住；
/// 1709 之后微软把这个动词删掉了（Win11 上枚举动词只剩「固定到开始」），
/// 调用 InvokeVerb("taskbarpin") 不报错也不做事，只能靠 IsPinned 事后判断。
/// 所以这里只负责「试一次」和「查结果」，失败由界面提示用户右键固定。
/// </summary>
public static class TaskbarPinService
{
    private static string PinnedDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

    /// <summary>请求 shell 固定到任务栏（旧系统生效，新系统静默无效）。</summary>
    public static void RequestPin(string exePath)
    {
        try
        {
            var dir = Path.GetDirectoryName(exePath);
            if (string.IsNullOrEmpty(dir))
                return;

            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null)
                return;

            var shell = Activator.CreateInstance(shellType);
            var folder = shellType.InvokeMember("Namespace", BindingFlags.InvokeMethod, null, shell, [dir]);
            if (folder is null)
                return;

            var item = folder.GetType().InvokeMember(
                "ParseName", BindingFlags.InvokeMethod, null, folder, [Path.GetFileName(exePath)]);
            item?.GetType().InvokeMember(
                "InvokeVerb", BindingFlags.InvokeMethod, null, item, ["taskbarpin"]);
        }
        catch
        {
            // 动词不存在或 shell 忙时什么也不做，交给调用方按 IsPinned 判断
        }
    }

    /// <summary>任务栏固定目录里是否有指向这个 exe 的快捷方式。</summary>
    public static bool IsPinned(string exePath)
    {
        try
        {
            if (!Directory.Exists(PinnedDir))
                return false;

            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
                return false;

            var shell = Activator.CreateInstance(shellType);
            var fullExe = Path.GetFullPath(exePath);

            foreach (var lnk in Directory.EnumerateFiles(PinnedDir, "*.lnk"))
            {
                try
                {
                    var shortcut = shellType.InvokeMember(
                        "CreateShortcut", BindingFlags.InvokeMethod, null, shell, [lnk]);
                    var target = shortcut?.GetType().InvokeMember(
                        "TargetPath", BindingFlags.GetProperty, null, shortcut, null) as string;

                    if (!string.IsNullOrEmpty(target) &&
                        string.Equals(Path.GetFullPath(target), fullExe, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                catch
                {
                    // 单个快捷方式损坏不影响其它条目
                }
            }
        }
        catch
        {
            // 没有权限读固定目录时按「未固定」处理
        }

        return false;
    }
}
