# FlyFire DLAN Player 0.0.42 三次审查

审查对象：`2de1547`（0.0.42 全部改动）+ 当前工作区。方法：复读本轮 diff、全量 grep 校验、文案键一致性脚本校验、Range 用例端到端实测。

结论：0.0.41 的两处 P0 已确认从源头消除；本轮**自己引入 1 个 P1 回归**（双击判定被全系统点击污染），另有 6 条 P2 与 3 条系统性缺口。



***

## P1：双击判定被 "别的程序的点击" 污染（0.0.42 引入）

0.0.42 为了修 "窗口在后台时首次点击被漏记"，把时间戳记录提到了函数最前面：



```
var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
var now = DateTime.UtcNow;
var isDouble = (now - lastMouseDownTime).TotalMilliseconds <= 400 && 位置差 <= 10px;
lastMouseDownTime = now;          // ← 全系统每一次左键都记
lastMouseDownX = data.Pt.X;
lastMouseDownY = data.Pt.Y;
```

这份时间戳现在记录的是**系统范围内每一次左键**。典型误触发路径：



1. 播放器最大化在浏览器后面，视频画面位于屏幕中央

2. 用户在浏览器里于屏幕中央双击两下（换标签页、打开文件夹）

3. 切回播放器，在画面中央点一下 —— 距上一次点击 < 400 ms、坐标差 < 10 px，判定成双击

4. 结果：本该是 "单击暂停"，实际直接进了全屏

**正确做法**：只认 "命中窗口属于本进程" 的点击。这既挡住别的程序的点击，又仍然修得动最初那个 bug —— 因为窗口处于后台时的激活点击，`WindowFromPoint` 命中的本来就是我们的窗口（只是当时 `GetForegroundWindow` 还指向前台程序）。



```
var hitWnd = WindowFromPoint(new Point(data.Pt.X, data.Pt.Y));
GetWindowThreadProcessId(hitWnd, out var hitPid);
if (hitPid == (uint)Environment.ProcessId) { /* 记时间戳、判双击 */ }
```

代价是每次左键多两次极轻的 API 调用（`WindowFromPoint` 不跨进程读内存），远低于原来的 `EnumChildWindows` + `TransformToAncestor`。



***

## P2 组



1. **投屏巡检出一次超时就整条停摆**：`CastDiagnosticLoopAsync` 的 `try` 包住整个 `while`，而 `GetPositionSecondsAsync` 现在抛的是 `TimeoutException`（0.0.41 之前是 `TaskCanceledException`），异常穿出循环直接结束巡检，之后 `cast.log` 不再有巡检记录。应把 `try/catch` 移进循环体。

2. **音频输出设备选择不持久化**：`SetAudioDevice` 只在右键菜单里调用，`ISettingsService` 里没有对应字段，重启后回到系统默认，用户每次开机都要重选。建议加 `settings.AudioDeviceId` 并在 `BuildCore` 后应用。

3. `IsDefault`**&#x20;已成死代码**：实现改为 `DefaultCoverage.Matched > 0` 后，全工程只有接口声明和它自己，没有任何调用点（都走 `DefaultCoverage`）。要么删接口成员，要么注释写清 "仅表示至少一个格式生效"，避免后来者按 "全部生效" 理解。

4. **0 字节文件分享丢了 DLNA 头**：`ServeFileAsync` 对空文件提前 `return`，绕过了 `transferMode.dlna.org` / `contentFeatures.dlna.org`。空文件本来也放不出画面，影响可忽略，但既然是 DLNA，一致性上应补齐。

5. `MediaSliceService`**&#x20;的 sout 路径拼接**：`:sout=#std{access=file,mux=ts,dst=<路径>}` 是纯字符串拼接，路径含 `,` `{` `}` 时 libVLC 选项解析会错位。临时目录通常干净，但用户名带特殊字符时会出现；建议先转义或改用不含特殊字符的短临时名。

6. **单实例保护仍缺失（叠加上新的下载逻辑更危险）**：`LibVlcRuntimeService` 第 113–121 行是 " 先清空 `runtime\libvlc\3.0.21` 再解压 "。同时开两个实例时，A 正在解压、B 判定未就绪又清空重下，最终两边都拿不到完整内核，用户看到的是" 内核反复下载失败 "。



***

## 复检通过（有证据）



* **P0-1 已从源头消除**：全工程 grep `.Timeout =` **零结果**（除构造器内联初始化），共享 `HttpClient` 上不存在任何构造后赋值；超时统一走每请求 CTS。

* **文案一致性**：`LocalizationService` 共 460 条，脚本校验每条恰好 9 个语言；代码里 `L("…")` / `loc.Get("…")` 引用的键 **0 个缺失**。

* **Range 行为端到端**（1000 字节样本，真实 HTTP）：`无 Range 200/1000`、`bytes=0-9 206/10`、`bytes=500- 206/500`、`bytes=-500 206/500 (500-999/1000)`、`bytes=-0 416`、`bytes=5000- 416`、`0 字节 + Range 200/0`。

* **音频设备参数**：`module=NULL`（切设备）与 `deviceId=""`（回默认）两个语义都在本机 libvlc 3.0.21 上实测过。

* **构建 / 发行**：Debug 与 Release 均 0 警告 0 错误；`0.0.42.0`；v0.0.42 Release 非草稿、附件 117,079,783 字节、sha256 `20c57dda…46bf47`。

* `async void CastButton_Click` 里唯一的 await 目标 `DiscoverCastDevicesAsync` 自带 `try/catch`，不会因新的 "致命异常即退出" 策略把程序打掉。



***

## 建议

出 0.0.43：修 P1（双击污染）+ P2-1（巡检 try 位置）+ P2-3（清死代码），并把 P2-2（音频设备持久化）一并做掉；P2-5、P2-6 与 WebView2、CI 一起排期。