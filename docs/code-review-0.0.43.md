# FlyFire DLAN Player 0.0.43 四次审查

审查对象：`8b1827a`（0.0.43 全部改动）+ 此前未逐行读过的服务（`App`、`PlaybackHistoryService`、`PlaylistService`、`SubtitleService`、`HtmlPageService`、`GpuService`）。
结论：0.0.43 的三处改动**本身没有新问题**；本轮在**状态文件持久化**与**音频采集回调**上各发现 1 条 P2。

---

## P2-1：`history.json` / `playlist.json` 仍是"裸写"，截断即全丢

`SettingsService.Save()` 在 0.0.42 已经改成"写 `.tmp` → `File.Replace` → 失败回退覆盖"。但另外两个同样存用户状态的文件没有跟着改：

```csharp
// PlaybackHistoryService.cs:160
File.WriteAllText(HistoryPath, JsonSerializer.Serialize(entries.Values.ToList(), JsonOptions));

// PlaylistService.cs:76
File.WriteAllText(PlaylistPath, JsonSerializer.Serialize(dtos, new JsonSerializerOptions { WriteIndented = true }));
```

后果链很明确：`File.WriteAllText` 先截断再写，进程被杀 / 断电 / 磁盘满发生在写入中途 → 文件只剩半截 JSON → 下次启动 `Load()` 的 `catch` 静默吞掉 → **整份播放历史或整个播放列表变成空的**，用户只看到"继续观看"和列表凭空消失，`app.log` 里连一行原因都没有。

三个文件现在是三种口径：settings 原子写、history/playlist 裸写、cache 直接删。修法是抽一个共用的 `JsonFileStore.WriteAtomic(path, json)`，三处统一调用。

顺便：`PlaybackHistoryService.Save()` 在持锁状态下同步写盘，而 `Record()` 运行在 UI 线程（进度回调），每 8 秒最多一次、200 条数据，量小可接受，但既然是同一次改动，可以顺手把写盘挪到线程池，避免机械硬盘上偶发的"拖动进度条一顿一顿"。

## P2-2：语音字幕的音频回调没有异常保护，一次 `ObjectDisposedException` 就是闪退

```csharp
// SubtitleService.cs:210-234
private void OnDataAvailable(object? sender, WaveInEventArgs e)
{
    var rec = recognizer;                 // ← 先取快照
    ...
    if (rec.AcceptWaveform(pcm, pcm.Length))   // ← 此时 recognizer 可能已被 Stop() 释放
```

`Stop()` 的执行顺序是"退订 → 停录 → `cap.Dispose()` → `recognizer.Dispose()`"，WASAPI 的采集回调跑在独立的捕获线程上，已经进到 `OnDataAvailable` 里的那次调用不会被退订撤销。`Stop()` 里 `cap.Dispose()` 也不保证等待回调返回，所以存在"回调正拿着 `rec`、`recognizer` 已被释放"的窗口，`AcceptWaveform` 抛 `ObjectDisposedException`。

而这个回调**整体没有 try/catch**，异常从捕获线程抛出 → 不属于 `DispatcherUnhandledException` → 落到 `AppDomain.UnhandledException` → **进程直接退出**（只在 `crash.log` 留一段栈）。用户感受是"关字幕的瞬间闪退"。触发概率不高，但代价是整程序。

修法两层：① `OnDataAvailable` 整体 `try/catch`，异常只记 `app.log`；② 停用顺序改成"先 `StopRecording()` 等采集线程收尾，再释放 recognizer"，或用 `Interlocked` 标志位让回调在 `Stop()` 后立刻返回。

---

## 复核通过（本轮读过、确认没问题）

- **0.0.43 三处改动**：钩子新增的 `hitPid != selfPid` 早退发生在写时间戳之前，`hitWnd/hitPid/selfPid` 也复用于后续诊断日志，无重复声明；`CastDiagnosticLoopAsync` 的 `try` 已在循环体内且 `OperationCanceledException when (token.IsCancellationRequested)` 只用于真取消；`AudioDeviceId` 在 `SettingsService` 里空串归一为 `null`，`PlaybackService.Initialize` 每次刷新期望设备，重建内核不会丢用户选择。
- **`App.xaml.cs`**：异常分级（IO/取消/超时/权限可恢复，其余弹框退出）、`TaskScheduler.UnobservedTaskException` 兜底、`OnExit` 依次 `Flush` 历史 → `Dispose` 播放/字幕/共享 → `Dispose` 容器，顺序正确。
- **`PlaybackHistoryService`**：归一化键（本地路径大小写/分隔符、URL 尾斜杠）覆盖了同一文件不同写法的命中；200 条上限按 `LastPlayedUtc` 淘汰；`Record` 对"刚开头 <5 s / 快结束 <20 s"不存断点，符合直觉。
- **`CastService`**：DIDL 用 `XElement` 构造，标题里的 `&`/`<` 由框架转义，无需手工 Escape。
- **`GpuService`**：DXGI 工厂与每个 adapter 都有 `finally Release`，`AllocHGlobal` 配 `FreeHGlobal`，无泄漏。
- **`HtmlPageService`**：Logo 走 `Lazy` 缓存 + 缩到 256px 内联 data URI，落盘走相对路径副本，`UTF8Encoding(true)` 带 BOM（IE 内核需要）。
- **`PlaylistService.Load`** 用 `IsPlayable` 过滤，文件夹不会混进列表。

---

## 建议

出 0.0.44：修 P2-1（抽原子写共用方法，history/playlist 接入）+ P2-2（回调 try/catch + 停用顺序）。这两条都不涉及界面，改动面小、可实测（原子写可以用"写入中途杀进程"的方式验证残留 `.tmp` 而原文件完好；字幕回调可以跑一次"开字幕→立刻关字幕"循环 50 次压测）。
