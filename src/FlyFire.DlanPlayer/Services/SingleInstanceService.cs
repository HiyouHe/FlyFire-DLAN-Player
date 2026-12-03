using System.IO;
using System.IO.Pipes;
using System.Text;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 单实例 + 进程间转发。
/// 双击媒体文件时 Windows 是直接再起一个进程，而本程序启动时要校验/解压 libVLC 运行时目录
/// （先清空再解压），两个实例同时跑会互删对方的 libvlc.dll → 后开的窗口不播放、先开的正在播的也会崩。
/// 所以：第一个进程持有命名互斥体并监听命名管道，后续进程只把文件路径转发过去然后自己退出。
/// </summary>
public static class SingleInstanceService
{
    private const string MutexName = @"Local\FlyFireDLANPlayer.SingleInstance.v1";
    private const string PipeName = "FlyFireDLANPlayer.Ipc.v1";

    // 必须持有到进程结束：一旦被 GC 回收，其它进程就抢得到互斥体了
    private static Mutex? mutex;

    /// <summary>尝试成为主实例；false 表示已有实例在运行。</summary>
    public static bool Acquire()
    {
        try
        {
            mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
            if (createdNew)
                return true;

            mutex.Dispose();
            mutex = null;
            return false;
        }
        catch (Exception ex)
        {
            // 互斥体都建不起来（权限/命名冲突）时宁可退回多开，也不要让用户打不开程序
            AppLog.Write($"单实例互斥体创建失败，按多实例继续：{ex.Message}");
            return true;
        }
    }

    /// <summary>把文件路径转交给已在运行的实例；成功返回 true，调用方应立刻退出。</summary>
    public static bool TryForward(string? path, int timeoutMs = 2500)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.None);
            // 对方可能在启动/忙，给足重试时间；连不上就退回自己打开
            client.Connect(timeoutMs);

            var bytes = Encoding.UTF8.GetBytes(path ?? string.Empty);
            client.Write(bytes, 0, bytes.Length);
            client.Flush();
            client.WaitForPipeDrain();
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Write($"转交给已运行实例失败（{timeoutMs}ms 内没连上管道）：{ex.Message}");
            return false;
        }
    }

    /// <summary>在主实例里常驻监听管道：收到路径就交给 UI 线程激活窗口并开播。</summary>
    public static void StartServer(Action<string?> onOpen)
    {
        _ = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        PipeName,
                        PipeDirection.In,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync().ConfigureAwait(false);

                    using var reader = new StreamReader(server, Encoding.UTF8);
                    // 客户端写完即关闭连接，ReadToEnd 会在 EOF 返回
                    var text = await reader.ReadToEndAsync().ConfigureAwait(false);
                    onOpen(string.IsNullOrWhiteSpace(text) ? null : text.Trim());
                }
                catch (Exception ex)
                {
                    AppLog.Write($"单实例管道监听异常，500ms 后重启监听：{ex.Message}");
                    await Task.Delay(500).ConfigureAwait(false);
                }
            }
        });
    }
}
