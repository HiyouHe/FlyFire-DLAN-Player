# 0.0.44 代码审查（第五轮）

审查范围：`Services/PlaybackService.cs`、`Services/FileAssociationService.cs`、`App.xaml.cs`、`installer/FlyFireDLANPlayer.iss`。
触发问题：用户上报「视频能开但无画面、时间不走、之后崩溃」、「要求默认关联所有视频文件类型」、「清理 GitHub 历史版本只留最新」。

## P0 视频无画面 / 卡死（0.0.41 引入，0.0.42–0.0.44 一直存在）

**根因**：`BuildCore` 的 `mediaPlayer.Playing +=` 回调里无条件同步调用 `ApplyAudioDevice(player)` →
`player.SetOutputDevice(...)`（即 `libvlc_audio_output_device_set`）。该 API 内部要等音频输出线程，而音频输出线程
此刻正等这个事件回调返回 → 死锁。

**表现**：`State=Playing`、`Length` 可读（如 8000ms），但 `Time/Position` 永远 0，视频区黑/白，之后暂停/拖动全卡。
用户从未选过音频设备时 `desiredAudioDevice` 为 null，代码传 `""`，所以**每个用户、每个文件都会踩**。

**实测证据**：
- 裸 libVLC 最小工程播放正常（`Time` 递增）；在 `Playing` 回调里调 `SetOutputDevice` 后程序卡死不退出、`t=1..6s Time=0ms`。
- 用真实 `PlaybackService.cs` 编译的隔离工程：修复前 `t=1..6s Time=0ms`；修复后 `t=2s Time=651ms`、`t=6s Time=4900ms`，`TakeSnapshot` 成功出帧。
- 真实应用 `PrintWindow(PW_RENDERFULLCONTENT)` 截图：修复前纯白/纯黑、时间 00:00；修复后彩条画面正常、进度 00:04。

**修复**：
1. `Playing` 事件仅在用户指定过设备（`!string.IsNullOrWhiteSpace(desiredAudioDevice)`）时才调 `QueueAudioDeviceApply`。
2. `QueueAudioDeviceApply`：捕获 `expected=player` 与 `token=stateGeneration`，`Task.Run` + `Delay(200)` 后校验代次与实例再应用。
3. `SetAudioDevice(string?)` 改为异步下发（`Delay(120)` + 实例校验），不阻塞 UI。
4. 删除 `StartMedia` 里起播前的同步 `ApplyAudioDevice`。

## P1 默认关联只写 Classes、实际不生效

原实现只写 `HKCU\Software\Classes\.ext` 默认值再打开 `ms-settings:defaultapps` 让用户手点。Win10/11 真正生效的是
`FileExts\.ext\UserChoice`（带哈希，程序写不了）。改为 `TakeOverAll()`：写类默认值（备份原程序）→ 删除指向别的程序的
`UserChoice` → 登记 `RegisteredApplications` + `Capabilities`。安装器新增默认勾选任务，安装后调 `--register-defaults`。

实测：本机接管 **42/42**；双击 `test-h264.mp4` 直接由本播放器打开并正常出画面（截图为证）。

## 其它

- 扩展名 31 → 42（`.m4v .qt .mpe .m1v .m2v .mp2v .3g2 .mxf .wtv .dvr-ms .amv`），卸载脚本清单同步，删掉 `RegisteredApplications`/`Capabilities` 残留。
- 未做：真实 DLNA 投屏、音频设备切换、双屏双击全屏三条路径本机无环境验证（无接收端、单显示器）。
