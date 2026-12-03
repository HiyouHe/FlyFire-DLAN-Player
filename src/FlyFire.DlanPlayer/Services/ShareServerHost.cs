using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 投屏共享进程（脱机供流）。
/// 主程序用 --serve 拉起一个同路径 exe 的无窗口实例，由它独占 HTTP 监听并对外提供文件；
/// 主程序退出后这个进程继续供流，电视能把整部片子播完。主程序通过命名管道登记/注销文件。
/// 因为是同一个 exe 路径，Windows 防火墙已有的允许规则直接复用，不会再弹「安全中心」询问框。
/// 共享进程不会自己退出：要结束它得在设置页点「结束投屏共享进程」。
/// </summary>
public static class ShareServerHost
{
    private const string PipeName = "FlyFireDLANPlayer.Share.v1";
    private const int ConnectTimeoutMs = 400;
    private static readonly object Gate = new();
    private static int cachedPort;

    public static string StateDirectory
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "FlyFire DLAN Player", "share");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string StatePath => Path.Combine(StateDirectory, "share-state.json");

    public static int Port => Volatile.Read(ref cachedPort);

    /// <summary>向共享进程发一条指令并读取一行应答；进程没起来或超时返回 null。</summary>
    public static string? Send(string command, int timeoutMs = 1500)
    {
        lock (Gate)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.None);
                client.Connect(timeoutMs);
                var bytes = Encoding.UTF8.GetBytes(command + "\n");
                client.Write(bytes, 0, bytes.Length);
                client.Flush();
                using var reader = new StreamReader(client, Encoding.UTF8);
                return reader.ReadLine();
            }
            catch
            {
                return null;
            }
        }
    }

    /// <summary>确保共享进程在跑；成功返回端口。</summary>
    public static bool EnsureRunning(out int port)
    {
        port = 0;
        var pong = Send("PING", ConnectTimeoutMs);
        if (pong is not null && TryParsePort(pong, out port))
        {
            Volatile.Write(ref cachedPort, port);
            return true;
        }

        // 没在跑：拉起同路径 exe 的 --serve 实例（无窗口、无主界面）
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            CastLog.Write("共享进程启动失败：找不到自身可执行文件");
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(exePath, "--serve")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory
            });
            CastLog.Write($"共享进程已拉起：{exePath} --serve");
        }
        catch (Exception ex)
        {
            CastLog.Write($"共享进程启动异常：{ex.GetType().Name}: {ex.Message}");
            return false;
        }

        // 等它把监听器开起来：最多 8 秒（首次启动要加载 .NET 运行时）
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(200);
            pong = Send("PING", ConnectTimeoutMs);
            if (pong is not null && TryParsePort(pong, out port))
            {
                Volatile.Write(ref cachedPort, port);
                CastLog.Write($"共享进程就绪：端口={port}");
                return true;
            }
        }

        CastLog.Write("共享进程 8 秒内未就绪");
        return false;
    }

    private static bool TryParsePort(string reply, out int port)
    {
        port = 0;
        // 应答格式：OK <port>
        var parts = reply.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && parts[0].Equals("OK", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(parts[1], out port) && port > 0;
    }

    /// <summary>用户手动结束：先礼后兵（SHUTDOWN 指令，超时按 pid 结束进程）。</summary>
    public static bool Stop()
    {
        var reply = Send("SHUTDOWN", 1200);
        if (reply is not null)
        {
            Volatile.Write(ref cachedPort, 0);
            CastLog.Write("共享进程已按指令退出");
            return true;
        }

        var pid = ReadStatePid();
        if (pid <= 0)
            return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            process.Kill(entireProcessTree: false);
            CastLog.Write($"共享进程无应答，已结束进程 pid={pid}");
            Volatile.Write(ref cachedPort, 0);
            return true;
        }
        catch (Exception ex)
        {
            CastLog.Write($"结束共享进程失败：{ex.Message}");
            return false;
        }
    }

    private static int ReadStatePid()
    {
        try
        {
            if (!File.Exists(StatePath))
                return 0;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(StatePath));
            return doc.RootElement.TryGetProperty("pid", out var pid) ? pid.GetInt32() : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// --serve 入口：阻塞运行直到收到 SHUTDOWN。返回进程退出码。
    /// 调用方（App）在启动任何界面之前处理这条分支。
    /// </summary>
    public static int Run()
    {
        var registry = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // 同一个管道只能有一个服务端：已经有实例在跑就直接退出，别抢端口
        if (Send("PING", 300) is not null)
        {
            AppLog.Write("共享进程已在运行，本次 --serve 直接退出");
            return 0;
        }

        LocalMediaShareService share;
        try
        {
            share = new LocalMediaShareService(registry);
        }
        catch (Exception ex)
        {
            AppLog.Write($"共享进程监听失败：{ex.Message}");
            return 1;
        }

        using (share)
        {
            var pid = Environment.ProcessId;
            WriteState(pid, share.Port, registry);
            AppLog.Write($"共享进程启动：pid={pid} 端口={share.Port}");

            var stop = new ManualResetEventSlim(false);

            // 源文件被删/移走时自动注销，避免电视端拿到 404 一直空转
            var watchdog = new Thread(() =>
            {
                while (!stop.IsSet)
                {
                    Thread.Sleep(10_000);
                    foreach (var kv in registry)
                    {
                        try
                        {
                            if (!File.Exists(kv.Value))
                            {
                                registry.TryRemove(kv.Key, out _);
                                CastLog.Write($"共享进程：源文件已不在，注销 {Path.GetFileName(kv.Value)}");
                                WriteState(pid, share.Port, registry);
                            }
                        }
                        catch
                        {
                            // 忽略单条异常
                        }
                    }
                }
            }) { IsBackground = true, Name = "FlyFireShareWatchdog" };
            watchdog.Start();

            while (!stop.IsSet)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None);
                    server.WaitForConnection();

                    using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);
                    using var writer = new StreamWriter(server, new UTF8Encoding(false), 1024, leaveOpen: true)
                    {
                        AutoFlush = true
                    };

                    var line = reader.ReadLine()?.Trim();
                    var reply = HandleCommand(line, share, registry, pid);
                    try { writer.WriteLine(reply); } catch { }

                    if (line is not null && line.StartsWith("SHUTDOWN", StringComparison.OrdinalIgnoreCase))
                        stop.Set();
                }
                catch (Exception ex)
                {
                    AppLog.Write($"共享进程管道异常（继续）：{ex.Message}");
                    Thread.Sleep(300);
                }
            }

            stop.Set();
            TryDeleteState();
            AppLog.Write("共享进程退出");
        }

        return 0;
    }

    private static string HandleCommand(
        string? line, LocalMediaShareService share, ConcurrentDictionary<string, string> registry, int pid)
    {
        if (string.IsNullOrWhiteSpace(line))
            return "ERR empty";

        // 指令格式：VERB [token] [path...]；path 里可能有空格，只在前两段切开
        var verb = line;
        string? token = null;
        string? path = null;
        var firstSpace = line.IndexOf(' ');
        if (firstSpace > 0)
        {
            verb = line[..firstSpace];
            var rest = line[(firstSpace + 1)..];
            var secondSpace = rest.IndexOf(' ');
            if (secondSpace > 0)
            {
                token = rest[..secondSpace];
                path = rest[(secondSpace + 1)..].Trim();
            }
            else
            {
                token = rest.Trim();
            }
        }

        switch (verb.ToUpperInvariant())
        {
            case "PING":
                return $"OK {share.Port}";

            case "ADD":
                if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(path))
                    return "ERR args";
                if (!File.Exists(path))
                    return "ERR missing";
                registry[token] = path;
                WriteState(pid, share.Port, registry);
                CastLog.Write($"共享进程：登记 {Path.GetFileName(path)} token={token[..Math.Min(8, token.Length)]}");
                return "OK";

            case "REMOVE":
                if (!string.IsNullOrWhiteSpace(token))
                    registry.TryRemove(token, out _);
                WriteState(pid, share.Port, registry);
                return "OK";

            case "CLEAR":
                registry.Clear();
                WriteState(pid, share.Port, registry);
                return "OK";

            case "SHUTDOWN":
                return "OK";

            default:
                return "ERR verb";
        }
    }

    private static void WriteState(int pid, int port, ConcurrentDictionary<string, string> registry)
    {
        try
        {
            var payload = new
            {
                pid,
                port,
                updatedAt = DateTime.Now.ToString("O"),
                files = registry.Select(kv => new { token = kv.Key, path = kv.Value }).ToArray()
            };
            File.WriteAllText(StatePath, System.Text.Json.JsonSerializer.Serialize(payload));
        }
        catch (Exception ex)
        {
            AppLog.Write($"共享进程状态写入失败：{ex.Message}");
        }
    }

    private static void TryDeleteState()
    {
        try { if (File.Exists(StatePath)) File.Delete(StatePath); } catch { }
    }
}
