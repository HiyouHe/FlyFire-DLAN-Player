# FlyFire DLAN Player 代码审查报告（0.0.40）

审查范围：`src/FlyFire.DlanPlayer` 全部 C#/XAML（约 11,000 行）、`installer/`、`tools/auto-release.ps1`、工程与发布配置。
审查方式：全量通读 + 缺陷模式扫描（async void / .Result / 空 catch / 硬编码路径 / 重复 HttpClient / 阻塞调用）+ 编译验证（Release 0 警告 0 错误 + 打包实测）。

结论：**编译干净不代表行为正确。** 本次共确认 24 项问题，其中 5 项会直接让用户看到错误行为或让自动化发布静默成功但其实失败。

---

## P0 必须修（会直接产生错误行为）

### 1. 全局鼠标钩子在每次系统左键点击上都做重活（本次 0.0.40 引入的回归）
`MainWindow.xaml.cs:357-427`

钩子是 `WH_MOUSE_LL`，**全系统生效**：在任何程序里点一下鼠标都会进来。当前无条件执行：
- `WindowFromPoint` + `GetClassName`
- `PointFromScreen` + `CenterArea.TransformToAncestor`（强制布局计算）
- **`GetVideoSurfacePhysicalRect()` → `EnumChildWindows` 枚举主窗口全部子窗口**
- `File.AppendAllText` 写 `doubleclick.log`（在 `Scene == Playing/Fullscreen` 时每次都写）

后果：播放中整个 Windows 的鼠标点击都被挂上一个跨进程钩子回调 + 磁盘写；低配机上点击会有可感知延迟，日志文件无限增长（无轮转、无上限）。

修法：回调第一行就判 `GetForegroundWindow() != mainWindowHandle` 直接 `CallNextHookEx` 返回；`videoRect` 只在命中主窗口后才算；日志改为仅在 `dbl` 判定成立时写。

### 2. 时长未知的网络流拖动进度条，永远跳到 0 秒
`ViewModels/MainViewModel.cs:640-642`

```csharp
// 时长未知（LengthSeconds<=0）时不钳到 0，允许网络流按点击位置跳转
var max = LengthSeconds;
var seconds = (long)Math.Clamp(Math.Round(value), 0, Math.Max(0, max));
```
注释和代码相反：`LengthSeconds` 为 0 时 `Clamp(value, 0, 0)` 恒等于 0。直播/HLS/未知时长源一旦拖动就回到开头。`PlaybackService.Time` 的 setter 本身对无时长源处理是对的，是 VM 抢先钳死了。

修法：`LengthSeconds > 0 ? Math.Min(value, LengthSeconds) : value`。

### 3. 自动发布脚本可能在构建失败时继续发布
`tools/auto-release.ps1:155-160`

```powershell
& $builder -Version $version 2>&1 | ForEach-Object { Write-Log $_ }
$buildCode = $LASTEXITCODE
```
`build-installer.ps1` 是 PowerShell 脚本，抛 `throw` 时**不设置 `$LASTEXITCODE`**，读到的是上一条原生命令（`git push`）的 0 → 判定成功，接着去 `gh release create`，结果可能发布一个旧包或缺包。

修法：`try { & $builder ... ; if (-not $?) { throw } } catch { Fail ... }`，或改用 `powershell.exe -File ... ` 走进程并检查 `$LASTEXITCODE`。

### 4. `build-installer.ps1` 默认版本号硬编码在 0.0.37
`installer/build-installer.ps1:15`

`param([string]$Version = "0.0.37")`。任何人直接跑脚本（不带 `-Version`）都会拿 `publish\0.0.37` 打 0.0.37 的包，而 csproj 已是 0.0.40 —— 包里版本号、安装目录、卸载项全是错的。

修法：默认值从 csproj `<Version>` 读取，读不到才报错。

### 5. UI 线程异常被全部吞掉，进程带病继续跑
`App.xaml.cs:23-27`

`DispatcherUnhandledException` 里无条件 `args.Handled = true`。任何空引用、绑定错误后的状态破坏都会被吞，窗口继续半死不活，用户只看到"点了没反应"，日志里也没有明确提示。

修法：只对已知可恢复异常（如 `IOException`、`OperationCanceledException`）标 `Handled`，其余记录后提示并退出；同时补 `TaskScheduler.UnobservedTaskException`（现在多处 `_ = SomeAsync()` 的异常完全无影）。

---

## P1 功能"名不副实"或数据/协议错误

### 6. 「设为默认播放器」在 Windows 10/11 上不生效
`Services/FileAssociationService.cs:108-136`

只写了 `HKCU\Software\Classes\.mp4` 默认值。Win10 起实际默认程序由 `UserChoice`（带哈希保护）决定，覆盖 `.ext` 默认值无效。用户点完按钮、提示成功，双击 mp4 还是原来的播放器。

修法：改为调 `IApplicationAssociationRegistrationUI::LaunchAdvancedAssociationUI` 打开系统"默认应用"页，或明确改文案为"在系统中选择默认程序（打开设置）"。`IsDefault` 也该基于 `UserChoice` 判断，否则永远显示"未设为默认"。

### 7. 音频输出设备设置很可能不生效
`Services/PlaybackService.cs:328-330`、`590-598`

`libvlc_audio_output_device_set` 要求音频输出已创建，现在在 `new MediaPlayer(...)` 之后立刻调用（播放前），native 层通常直接返回 -1 被忽略；`SetAudioDevice` 也没有在 `StartMedia`/起播后重放一次。
另外 `SetOutputDevice(deviceId!, null!)` 用 `null!` 压掉可空警告，恢复系统默认（`deviceId == null`）时空引用语义不明；`SetAudioDevice` 这条也没有 try/catch，设备失效会抛到 UI。

修法：在 `StartMedia` 起播后（`Playing` 事件里）再 apply 一次 `desiredAudioDevice`；`deviceId` 为空时传 `""` 或跳过调用；统一包 try/catch。

### 8. HTTP Range 后缀请求解析错误
`Services/LocalMediaShareService.cs:197-233`

`Range: bytes=-500`（要最后 500 字节）被解析成 `start=null, end=500`，然后 `start` 默认 0 → 返回**文件开头** 501 字节。部分渲染器拖到末尾就用后缀范围，表现为"拖到最后播不动/直接结束"。
另外 `start` 超出文件长度时应返回 `416`，现在被钳成 1 字节。

修法：`Start == null && End != null` 时 `start = max(0, length - End)`、`end = length - 1`；越界返回 416。

### 9. DLNA 分享缺少渲染器必需响应头、且每次 seek 新建连接
`Services/LocalMediaShareService.cs:237-245`

没有 `transferMode.dlna.org: Streaming`、`contentFeatures.dlna.org`，也没有 `Accept-Ranges` 之外的时间戳头；`Connection: close` 让每次 Range 请求都重建 TCP。部分电视（尤其老三星/LG）会直接拒绝播放或拖动卡死。

修法：加 `transferMode.dlna.org`、`contentFeatures.dlna.org: DLNA.ORG_OP=01;DLNA.ORG_CI=0;DLNA.ORG_FLAGS=...`；保持短连接但改为支持 keep-alive。

### 10. 共享浏览不分页，超出后静默丢内容
`Services/ShareBrowseService.cs:54-57`

`StartingIndex` 恒为 `"0"`，`RequestedCount` 取设置值（最大 5000）。设备共享超过该数量时，后面的文件永远看不到，也没有"加载更多"。

修法：读 `TotalMatches`，列表底部按页追加（`StartingIndex = 已加载数`）。

### 11. SSDP 发现过程中被描述文件下载阻塞
`Services/DlanDiscoveryService.cs:124-158`

接收循环里 `await TryCreateDeviceAsync(...)`，内部 `http.GetStringAsync(location)` 超时 4 秒且**串行**。网络里同时有 5 台设备响应时，收包循环会被卡 20 秒，后续响应全部错过（表现为"刷新后设备反而变少"）。

修法：解析描述文件改成 `_ = Task.Run(...)` 并发，收到就入字典（加锁），循环只管收包。

### 12. 每请求新建 HttpClient（4 处）
`CastService.cs:CreateHttp`、`ShareBrowseService.cs:30`、`UrlMediaService.cs:185`、`SubtitleService.cs:83`

`using var http = new HttpClient(...)` 每次调用都新建 + 释放。投屏诊断每 15 秒一次、拖动每次一次、浏览每级目录一次 —— TIME_WAIT 堆积，长时间使用后会连接失败（典型症状：用久了"投屏没反应"）。

修法：按"是否禁用代理 + 超时"两类各建一个静态 `HttpClient`（`SocketsHttpHandler` + `PooledConnectionLifetime`）。

### 13. 安装包 libVLC 检测路径与实际布局不符
`installer/FlyFireDLANPlayer.iss:164-168`

只查 `runtime\libvlc.dll` 和 `runtime\libvlc\libvlc.dll`，实际解压布局是 `runtime\libvlc\<版本>\vlc-<版本>\libvlc.dll`。结果：已经装好内核的机器，安装向导仍显示"libVLC 未下载"。

修法：改成扫 `runtime\libvlc\**\libvlc.dll`（Inno 用 `FindFirst` 递归，或直接查 zip 解压后的固定子目录）。

### 14. 卸载不清理文件关联
`installer/FlyFireDLANPlayer.iss:457-467`

只问是否删 `%LOCALAPPDATA%`。程序在 HKCU 写的 `Software\Classes\FlyFireDLANPlayer.Media` 和 31 个扩展名的 `OpenWithProgids` 值全部残留，卸载后"打开方式"里还挂着已删除的程序，双击会弹"找不到应用"。

修法：`CurUninstallStepChanged(usUninstall)` 里 `RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\FlyFireDLANPlayer.Media')` 并逐个删扩展名下的 ProgId 值（先调一次 `Restore` 逻辑还原默认值）。

### 15. publish 目录不清理，旧版本残留文件被打进安装包
`installer/build-installer.ps1:43-52`

`dotnet publish -o $publishDir` 不会清空目标目录。改过依赖、删过文件后，旧 DLL/旧 htm 会一起打包，出现"升级后还是旧版本行为"这类灵异问题。

修法：publish 前 `Remove-Item $publishDir -Recurse -Force`（或 publish 到临时目录再整体替换）。

---

## P2 设计/维护性问题

### 16. 欢迎页/帮助页用的是 IE 内核 WebBrowser
`MainWindow.xaml:284`、`HelpWindow.xaml:34`

WPF `WebBrowser` 是 IE11 引擎，且没设 `FEATURE_BROWSER_EMULATION` → 默认 IE7 文档模式，flex/grid/圆角/现代 CSS 全部退化，之前那次"Logo 破图 + alt 文字"就是这个链路上的典型表现。长期应迁到 WebView2。

### 17. 没有单实例保护
无 `Mutex`/单实例重定向。双击 3 个视频文件 = 3 个进程，各自写 `settings.json`（最后写的赢，前一个进程的设置丢失）、各自起本地共享服务、各自装鼠标钩子。

### 18. `settings.json` 非原子写入
`Services/SettingsService.cs:127` 直接 `File.WriteAllText`。断电/崩溃写一半 → 下次启动解析失败 → 静默回落默认值，用户所有偏好丢失。
修法：写 `.tmp` 再 `File.Replace`。

### 19. 版本号要手工改三处
`FlyFire.DlanPlayer.csproj:11-13`（`Version` / `AssemblyVersion` / `FileVersion`）。漏改会出现"关于里是 0.0.40、文件属性是 0.0.39"。建议只留 `<Version>`，另两个用 `$(Version)` 派生。

### 20. `doubleclick.log` / `cast.log` 无轮转
`MainWindow.xaml.cs:453-469` 每次点击追加，永不裁剪；`AppLog` 有 1MB 轮转但这几个没有。长期运行会积累成几十上百 MB。

### 21. 安装脚本的多屏定位依赖 x86 stdcall 栈布局
`installer/FlyFireDLANPlayer.iss:220-241` 把 POINT 打包进 Int64 传给 `MonitorFromPoint`。这是 Pascal Script 传不了结构体的绕法，在当前 32 位 Setup 上成立；若 Inno 升级为 64 位 Setup，x64 调用约定下会取到错误值（表现为向导乱摆或摆回主屏）。代码里已有注释，建议再加一条版本断言或在下次升级 Setup 时优先验证。

### 22. 多处 ponytail 式 fire-and-forget，异常不可见
`MainViewModel.cs` 中 `_ = PlayMediaAsync(...)`、`_ = PushCastActionAsync(...)`、`_ = Task.Run(...)`。task 异常无人观察，出问题只能靠日志碰运气。建议统一包一层 `SafeFireAndForget(Func<Task>, string tag)` 记录异常。

### 23. `LogDoubleClick` 无并发锁
`File.AppendAllText` 从钩子线程和 UI 线程都可能写，交错写可能产生半行日志（`AppLog` 有 `lock`，这里没有）。

### 24. 无测试、无 CI
`.github` 下没有 workflow。每次改动全靠手工实机跑（本轮双屏问题就是"本机只有一块屏"卡住的）。至少应加：编译 CI + 针对 `ParseRange`、`ParseDuration`、`ReadRequest`、`Math.Clamp` 这类纯函数单测——这几个恰恰是本次查出的 bug 所在。

---

## 已经确认没问题的部分（供参照，避免重复怀疑）

- `MainWindow` 多显示器全屏几何：`MonitorFromWindow` + 物理像素 + 两段式写属性，单屏实测 (0,0) 1920×1080 正确。
- 安装向导摆位：`MonitorFromPoint(Int64 打包)` + `poDesigned`，实测落 (654,304) 居中，双屏公式正确。
- `WM_GETMINMAXINFO` 限制最大化到当前显示器工作区，实现正确。
- 硬解回退看门狗：4 秒判定按 `stateGeneration` 代际比对，重建播放器后不会误触发。
- 断点续播：`Record` 内部按 8 秒节流落盘 + `OnExit` 强制 `Flush`，逻辑完整。
- 播放历史/播放列表 JSON 损坏时回落默认，不会崩。
- `DlanDiscoveryService` 不对组播地址 `Connect`、逐网卡指定出站接口 —— 这两点是对的，别改。
