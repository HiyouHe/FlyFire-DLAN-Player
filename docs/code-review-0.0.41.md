# FlyFire DLAN Player 0.0.41 二次审查

审查对象：`0af3fce`（0.0.41 全部改动）+ 当前工作区代码。
方法：逐文件读改动 + 全量扫描 `HttpClient` / `async void` / fire-and-forget / 注册表 / Range 解析，关键结论均在本机实测验证，不靠推测。
结论：**0.0.41 修好了上一轮的 15 项，但新引入了 2 个 P0 级回归，其中「投屏/浏览只能成功一次」属于功能级失效，必须尽快出 0.0.42。**

---

## 汇总

| # | 级别 | 位置 | 问题 |
|---|------|------|------|
| 1 | **P0** | `CastService.cs:349`、`ShareBrowseService.cs:74` | 复用 HttpClient 后每次请求改 `Timeout` → 第二次请求起必抛异常，投屏与共享浏览全面失效 |
| 2 | **P0** | `PlaybackService.cs:354` | 音频设备切换传 `module=""`，libVLC 只有 `NULL` 才生效 → 选设备等于没选 |
| 3 | P1 | `DlanDiscoveryService.cs:120` | 发现仍每次 new HttpClient 并 `using`，后台任务拿到已释放的客户端，设备停留在无 ControlURL 的占位对象 |
| 4 | P1 | `MainWindow.xaml.cs` `LogDoubleClick` | 512 KB 轮转的「读全文 + 重写」跑在全局鼠标钩子线程，超时会被系统摘钩子 |
| 5 | P1 | `UrlMediaService.cs` | `SendAsync` 不抛 HTTP 错误，404/403 页面被当正文解析 |
| 6 | P1 | `FileAssociationService.IsDefault` | 要求 31 个扩展名 UserChoice 全指向本程序，Win10/11 上不可能 → 永远显示"未生效" |
| 7 | P2 | `MainWindow.xaml.cs` 钩子 | 窗口在后台时首次点击只激活窗口、不记录时间戳，"点回来立刻双击"要双击两次 |
| 8 | P2 | `LocalMediaShareService.BuildContentFeatures` | 无 PN 的类型输出空 `DLNA.ORG_PN=`；mp4 一律标 SD 档 |
| 9 | P2 | `LocalMediaShareService.ServeFileAsync` | 0 字节文件带 Range 返回 206 却无 `Content-Range`；`bytes=-0` 未按 416 处理 |
| 10 | P2 | `SettingsService.Save` | `File.Replace` 失败整段被吞，设置静默丢失并残留 `.tmp` |
| 11 | P2 | `installer\FlyFireDLANPlayer.iss` | 扩展名清单与 C# 里各存一份；卸载未清 `UserChoice` |
| 12 | P2 | `MainViewModel.LoadSharesAsync` | `page.Items.Count >= 200` 硬编码，与 `BrowsePageSize` 设置脱节 |
| 13 | P2 | `README.md:6` | 顶部版本仍写 0.0.40，0.0.41 只加了 changelog 段 |

---

## P0-1 复用的 HttpClient 被改成「每次请求改 Timeout」

`CastService` 与 `ShareBrowseService` 都把 `CreateHttp()` 换成了实例字段，但保留了这一行：

```csharp
http.Timeout = TimeSpan.FromSeconds(Math.Clamp(settings.SoapTimeoutSeconds, 3, 60));
using var response = await http.SendAsync(request, cancellationToken);
```

`HttpClient` 是「一旦开始过请求，属性就不能再改」的。本机实测（.NET 10）：

```
第一次请求已完成
设置 Timeout 抛异常: InvalidOperationException / This instance has already started one or more requests.
Properties can only be modified before sending the first request.
```

后果，两处都成立：

- **投屏**：第一次 `Play` 成功，此后 `Pause/Seek/GetTransportInfo` 全部抛 `InvalidOperationException`；投屏诊断循环每 15 秒一次，第一次投屏 15 秒内就会炸，界面报投屏失败，接收端停在旧状态。
- **共享浏览**：第一次进设备目录能出列表，点进任意子目录（第二次 `GetSharesAsync`）就抛异常，`LoadSharesAsync` 的 catch 把它变成"读取失败"，等于 DLNA 浏览只剩一层。

这是 0.0.41 的 P1「HttpClient 复用」改动直接引入的回归，0.0.40 反而是正常的。

**修法**：客户端固定 `Timeout = Timeout.InfiniteTimeSpan`，超时交给每次请求自己的 CTS：

```csharp
using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(settings.SoapTimeoutSeconds, 3, 60)));
using var response = await http.SendAsync(request, cts.Token);
```

并在 catch 里把「非用户取消的 `OperationCanceledException`」翻成超时错误，保持原有提示文案。

---

## P0-2 音频输出设备：`module=""` 不等于 `module=null`

```csharp
var deviceId = string.IsNullOrWhiteSpace(desiredAudioDevice) ? string.Empty : desiredAudioDevice;
player.SetOutputDevice(deviceId, string.Empty);   // ← 这里
```

libVLCSharp 自己的文档写得很明确：`SetOutputDevice(deviceId, module)` —— *"If the module parameter is NULL, audio output will be moved to the device specified by the device identifier string immediately. This is the recommended usage."* 传非空 module 只是把设备串存成「该模块的配置项」，模块名对不上就永远不用。

本机用 libVLC 3.0.21（就是安装包带的那版内核）直接调 `libvlc_audio_output_device_set` 实测：

```
module=""   返回值 = 0
  之后设备 = <null>                                            ← 没有任何变化
module=null 返回值 = 0
  之后设备 = {0.0.0.00000000}.{a6a9a827-...-8c418b74df8d}      ← 立刻切到目标设备
```

所以 0.0.41 这一改不但没修好「选了设备没反应」，反而让它**必然**不生效——原来 `null!` 至少在时序对上时能切。

**修法**：module 传 `null`（`#pragma warning disable CS8625` 或抽一个内部方法统一屏蔽可空警告），保留新增的「起播时重放」时序修复。

---

## P1 组

### 3. 发现服务仍在每次刷新 key 新建 HttpClient

```csharp
using var http = new HttpClient(new HttpClientHandler { UseProxy = false, Proxy = null }) { Timeout = 4s };
```

方法返回时 `using` 会把它 Dispose，而 `pendingDescriptions` 里的任务最多还要跑 4 秒（`Task.WhenAny(..., Task.Delay(4s))` 只是不再等，任务本身没停）。被释放的客户端让这些任务全部落进 `catch`，设备就永远停在 `BuildPlaceholderDevice` 建出来的占位上——没有 `ContentDirectoryControlUrl`、没有 `ConnectionManagerControlUrl`，界面上能看到设备但点进去投屏/浏览都是失败。同时每次刷新仍是一批 TIME_WAIT。

**修法**：与 CastService 一致，改成不发 Dispose 的静态客户端；占位对象保留没错，但要能靠复用客户端真正补全。

### 4. 日志轮转写在全局鼠标钩子线程里

`LogDoubleClick` 在超 512 KB 时 `File.ReadAllText`（最多 512 KB）+ `File.WriteAllText` 重写，整段跑在 `WH_MOUSE_LL` 回调里。Windows 对低级钩子有 `LowLevelHooksTimeout`（默认 300 ms），超时后**直接摘掉钩子**，且不通知程序——表现为"双击全屏某次之后彻底没反应"，`doubleclick.log` 也不再增长，极难排查。

**修法**：超限就直接 `File.WriteAllText(path, "")` 或删文件（单次小写，微秒级），不要读全文；更稳的是把写日志丢进 `ConcurrentQueue` + 后台 Timer 刷盘。

### 5. UrlMediaService 不再识别 HTTP 错误

`GetStringAsync` 遇非 2xx 会抛，`SendAsync` 不会。现在 404/403 的错误页会被当成网页正文去匹配播放地址，用户看到的是"没找到可播放地址"，把真正原因（站点拒绝/链接失效）藏掉了。加一行 `pageResponse.EnsureSuccessStatusCode();` 即可。

### 6. IsDefault 的判定在 Win10/11 上必然为 false

`IsDefault` 要求 **31 个扩展名**的 `UserChoice` 全部等于 `FlyFireDLANPlayer.Media`。系统不允许程序写 UserChoice，只能用户在设置页一个个选，实际不可能全中。于是：`SetDefaultPlayer` 永远回显"未生效 + 去系统设置里选"，即使用户已经把 mp4 设成本播放器，这个按钮看起来也一直是坏的。

**建议**：`IsDefault` 改成统计口径（"已关联 2/31"），或在 UI 上把「已生效的扩展名数量」显示出来，全中是加分项不是前置条件。

---

## P2 组（可随 0.0.42 一起清）

7. **钩子提前 return 的时间戳**：窗口在后台时，第一次点击只负责激活窗口，钩子在前台判断处就 return，没有记录 `lastClickTicks`。于是"从别的程序点回播放器，再双击画面"不会进全屏，要再双击一次。把时间戳记录挪到前台判断之前即可（一行）。
8. **contentFeatures**：`PnForMime` 对 mkv/未知类型返回空串，拼出来是 `DLNA.ORG_PN=`，严格的接收端会拒收整条头；`video/mp4` 一律标 `AVC_MP4_MP_SD_AAC_MULT5`（SD 档），1080p 内容被标成 SD，挑刺的电视会拒播。建议：没有把握就不输出 `DLNA.ORG_PN`。
9. **Range 边界**：0 字节文件带 Range 会回 206 但没有 `Content-Range`（协议违规，部分渲染器会重试到超时）；`bytes=-0` 按规范应 416，现在给了最后一个字节。
10. **SettingsService**：`File.Replace` 在目标被占用/杀软锁定时抛异常，整段被 `catch {}` 吞掉——设置静默没保存，还留下 `settings.json.tmp`。补 `catch { File.Move(temp, SettingsPath, true); }` 兜底。
11. **卸载清理**：31 个扩展名数组和 `FileAssociationService.MediaExtensions` 各写一份，将来加格式必然漏；另外用户如果在系统设置里把某扩展名指到本程序（UserChoice 指向已删 ProgId），卸载后双击媒体文件会弹「选择打开方式」，可尝试 `RegDeleteKey(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.ext\UserChoice')`（有权限时成功，失败忽略）。
12. **`page.Items.Count >= 200`**：服务端已经按「本页是否装满」推断出 `TotalMatches`，VM 里又用写死的 200 判一次，两处阈值不一致（实际页大小取自 `BrowsePageSize`）。删掉 VM 里这半个条件即可。
13. **README**：顶部「版本：**0.0.40**」没跟着升，0.0.41 只补了 changelog 段。

---

## 本轮确认没问题

- 未知时长 Seek 钳位：`LengthSeconds > 0 ? clamp : max(0, value)`，直播/HLS 拖动不再回 0。
- 全局钩子前台判断本身：确实把「其他程序里的每次左键」挡在了 `WindowFromPoint`/`TransformToAncestor`/`EnumChildWindows` 之前，这条性能问题修干净了。
- 钩子日志只在 `isDouble` 时写，加 `lock` 串行，逻辑正确（只剩第 4 条的线程内耗问题）。
- 异常分类：`IOException/OperationCanceledException/TimeoutException/UnauthorizedAccessException` 吞、其余弹窗放行退出，`TaskScheduler.UnobservedTaskException` 也补上了；`async void` 的 `CastButton_Click` 未加 try/catch，但按新策略会走弹窗+退出，可接受。
- DLNA Range 后缀 `bytes=-500` 解析、起点越界 416 + `Content-Range: bytes */len`、`transferMode/ contentFeatures` 头、`Connection: close` 去重。
- `ShareBrowsePage(Items, TotalMatches)` + 分页翻页 + `ShareCount` 只在根目录写。
- `FileAssociationService.ReadEffectiveDefault`（先 UserChoice 再 Classes 兜底）、`ms-settings:defaultapps`、`OpenedSystemSettings`、新增 9 语言文案。
- `csproj` 单点版本 + `AssemblyVersion/FileVersion` 派生（实测生成 0.0.41.0）。
- `build-installer.ps1` 版本取自 csproj、publish 前清目录；`auto-release.ps1` 用 `$?`/catch 判成败并补了 gh 令牌回退（`-DryRun` 实测通过）。
- 安装向导 `HasLibvlcUnder` 递归查内核（深度 3），与本机 `runtime\libvlc\3.0.21\vlc-3.0.21\libvlc.dll` 布局匹配。
- 卸载清 ProgId 子树 + OpenWithProgids 值 + 被接管的默认值。
- `dotnet build` 0 警告 0 错误。

---

## 建议的 0.0.42 范围

必修：第 1、2（P0），第 3、4、5（P1）。
顺手清：6、7、8、10、12、13。
设计改造类（IsDefault 计数口径、卸载 UserChoice、WebView2、单实例、CI）单独排期。
