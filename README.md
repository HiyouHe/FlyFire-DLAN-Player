# FlyFire DLAN Player

Windows 桌面端「局域网共享浏览 + 本地播放」双模播放器。

- 版本：**0.0.30**（未经许可不得升级到 1.0.0）
- 许可证：**GPLv3**（见 `LICENSE`）
- 技术栈：.NET 10 / WPF / C#，MVVM + DI，LibVLCSharp 绑定 libVLC 运行时

## 已实现（首个可编译版本）

- 三栏主窗口：左侧设备列表、中间查看区/播放区、右侧共享内容列表
- 暗色主题与火焰橙 `#FF6B35` 按钮规范
- 标题栏右上角（最小化按钮前）显示当前版本号，设置页与欢迎页同步；版本号统一取自程序集
- 欢迎页 `Welcome.htm`（文案「欢迎使用飞火DLAN播放器」，无入口按钮）
- 首次运行自动下载 **libVLC 运行时**：并发探测华为云/阿里云/VideoLAN 官方 CDN/官方源，自动选最快线路，失败切换下一源，统一 SHA256 校验；安装包不含播放内核
- 基于 SSDP 的真实 DLAN（DLNA）设备发现，保留所有响应的设备；没有共享服务的设备在列表中置灰且不可选（仅表明网络上存在），无演示数据
- 通过 ContentDirectory SOAP 浏览真实共享内容，支持文件夹逐级进入与返回上级
- 选中设备 → 共享内容列表 → 点击播放的主流程
- 本地文件打开与播放、播放/暂停/停止/上一个/下一个、进度与音量
- 双击播放区进入全屏（仅在真正播放时生效；真全屏置顶并覆盖任务栏，再双击或 Esc 还原）
- 音频输出设备选择：底部「音频输出」菜单列出 libVLC 枚举的设备，支持系统默认与指定输出设备
- **倍速播放**：0.5× / 0.75× / 1× / 1.25× / 1.5× / 2×（libVLC Rate）
- **播放列表**：右栏「播放列表」切换，支持播放、移除单项；增删自动保存到本地存档，启动时自动恢复；清空需二次确认
- **DLNA 投屏**：AVTransport SOAP `SetAVTransportURI` + `Play`，投屏目标从支持 AVTransport 的设备中选择
- **AI 字幕（实时）**：Vosk 中文轻量模型首次自动下载（SHA256 校验），WASAPI 环回捕获系统音频，边播边逐句识别并显示字幕叠加层
- **停止清理**：停止播放时释放 Media 对象、清空时间/倍速/字幕；设置页显示缓存占用并可一键清理
- 设置窗口与关于窗口均为暗色自绘主题（TabControl/CheckBox 等控件同步适配）
- **地址栏播放**：工具栏下方可输入视频直链（含 M3U8/HLS、mp4 等）直接播放；输入网页地址会抓取页面中的视频源并列出候选供选择
- **设置页网络 / AI 字幕**：网络页可配置设备发现窗口、投屏发现时长、DLNA 请求超时、共享每页条数；AI 字幕页可配置字号、显示位置、是否显示临时识别结果，并支持模型下载/删除；均持久化到 settings.json
- 投屏按钮：投屏中点击即停止（并清空接收端画面），未投屏时点击弹出设备菜单；按钮宽度已收窄，工具栏按钮文案同步投屏状态
- **停止投屏读回验证**：发出 Stop 后通过 `GetTransportInfo` 读回真实传输状态，收到「假 OK」仍在播放时补发 Stop；清空队列与空 URI 之后再次读回，设备恢复播放会再补一次 Stop，全过程写入 cast.log
- **网页地址播放（yt-dlp）**：地址栏输入 B站等动态站点网页，随包附带的 `tools/yt-dlp.exe` 解析真实流地址；DASH 分离流（视频/音频分开）通过 libVLC `input-slave` 同步加载音轨；yt-dlp 失败时回退静态 HTML 正则提取
- **本地投屏预切片**：投屏本地文件时，先用 libVLC 把媒体从当前播放点转封装成 TS 临时文件再分享，渲染端从头播放即等于从当前点开始，绕开设备对 HTTP 流 Seek 的假 OK；停止/下次投屏时清理临时文件
- **进度条点击跳转**：点进度条任意位置直接跳到该处（IsMoveToPointEnabled），跳转后保持原有播放/暂停状态；时长未知的网络流不再把目标钳到 0；投屏中跳转推一次 Seek 并读回校验写 cast.log
- **版本号统一显示**：标题栏/状态栏/设置页/欢迎页均显示 `Ver：x.y.z`；地址栏三击可全选整行文字
- **播放模式**：控制条一个按钮循环切换「列表循环（默认）/顺序/单曲循环/随机」，选择持久化；视频播完按模式自动切集/重播/停住；上下条按模式取项（顺序模式到边界停住、随机模式避开当前项）
- **播放列表**：独立于设备共享列表，共享内容/网络播放均可「＋」加入；增删自动保存（单一 JSON 文件），启动时自动恢复到面板、不打断播放、不抢切集序列（播放上下文隔离）；无需手动保存/加载，清空需二次确认；播放模式只作用于当前播放来源（DLAN 共享列表 / 播放列表 / 本地单文件 / 地址栏单条），本地与网络单文件播完停住，不会跳到历史播放列表
- **右栏默认面板**：播放 DLAN 共享内容时默认显示共享列表，其余场景（启动/本地/网络/播放列表/停止）默认显示播放列表；点设备浏览目录为例外，仍显示共享内容；手动切换后不再被自动覆盖
- **进度条点击修复**：IsMoveToPointEnabled 下点击轨道由 Slider 类处理器标记 Handled，改用 handledEventsToo 注册按下/松开事件，按下时直接读已更新的 Value，松开先 Seek 再延迟复位 IsSeeking，避免滑块弹回旧位置
- **设备栏筛选**：默认只列出有 DLAN 共享服务的设备；底部「显示全部设备（N 台）」可展开/收起纯投屏接收端（灰显、不可选），刷新后保留开关状态；工具栏与控制条统一显示「播放列表」，播放模式图标改为与其他播放控制按钮一致的 16×16 矢量图案
- **启动置前**：从资源管理器双击运行时自动激活窗口，短暂置顶约 0.3 秒后恢复普通层级，避免窗口被资源管理器挡在后面（不长期置顶）
- **列表可滚动**：左栏设备列表、右栏共享列表、中间海报墙三处均可上下滚动（条目多时不再被裁切）
- **浏览不打断播放**：播放中点左侧设备只刷新共享列表、保留中间播放画面；Browse 海报墙顶部提供「▶ 返回播放」按钮可随时回到画面

## 待接入（明确的占位）

- X04 媒体库、X05 离线缓存等扩展功能入口已保留，功能待实现
- 编码前技术细节见 `docs/需求文档.md` 第 9 节（DLAN 协议确认、最低系统版本、4K/HDR、AI 模型许可证、下载策略）

## AI 字幕说明

字幕识别使用本地 Vosk 中文模型（`vosk-model-small-cn-0.22`，约 42 MB），首次启用时从 alphacephei 官方源下载并用固定 SHA256 `3af8b0e7e0f835ae9d414ce5df580237a3cfb08d586c9fbbb0f7ff29ad5b14ba` 校验。识别通过 WASAPI 环回捕获系统音频输出，因此会捕获本机正在播放的声音；请在需要字幕时开启，不需要时及时关闭以节省资源。模型文件位于 `%LOCALAPPDATA%\FlyFire DLAN Player\runtime\vosk`。

## 构建与运行

需要 .NET 10 SDK（本机已安装用户级 SDK：`%USERPROFILE%\.dotnet`）。

```bash
export PATH="$USERPROFILE/.dotnet:$PATH"
dotnet build FlyFire.DlanPlayer.slnx
dotnet run --project src/FlyFire.DlanPlayer/FlyFire.DlanPlayer.csproj
```

首次运行会下载 libVLC 运行时（约 77 MB）到：

```
%LOCALAPPDATA%\FlyFire DLAN Player\runtime\libvlc\3.0.21
```

## 局域网发现与防火墙

DLNA 设备发现依赖 UDP 1900（SSDP）与到设备的 HTTP/SOAP 连接。程序内部已对局域网请求**禁用系统代理**（避免 `HTTP_PROXY` 把 192.168 网段请求发到代理导致 403）。如果系统防火墙阻止了发现，可用管理员 PowerShell 放行局域网网段（不绑定 exe 路径，升级版本后仍有效）：

```powershell
New-NetFirewallRule -DisplayName "FlyFire - 允许局域网设备响应 (192.168/16)" `
  -Direction Inbound -Action Allow -Protocol UDP -RemoteAddress 192.168.0.0/16 -Profile Any
New-NetFirewallRule -DisplayName "FlyFire - 允许访问局域网设备 (192.168/16)" `
  -Direction Outbound -Action Allow -Protocol TCP -RemoteAddress 192.168.0.0/16 -Profile Any
```

投屏**本地文件**时，程序会在随机高位端口启动一个局域网 HTTP 分享服务，把本地文件暴露给渲染器拉取。若系统防火墙拦截，需额外放行入站 TCP（首次投屏本地文件时如失败可加此规则）：

```powershell
New-NetFirewallRule -DisplayName "FlyFire - 本地文件投屏 HTTP 分享" `
  -Direction Inbound -Action Allow -Protocol TCP -LocalPort 49152-65535 -RemoteAddress 192.168.0.0/16 -Profile Private
```

**投屏说明**：投屏按钮仅在本机正在播放（或投屏中）时可用，本机未播放时呈灰色、无法打开菜单，避免把上次播放的内容投出去；本机点「停止」会清空当前媒体信息。点「投屏」按钮会先做一次约 3 秒的快速发现再列出可投屏设备；本地文件会自动转为局域网 HTTP 地址推送（渲染器须能访问本机）。投屏策略：起点对齐本地当前进度（播放后延迟定位并读回校验）；此后由接收端**自行播放**，本机播放/暂停、拖动进度条时各推一次指令，进度不再自动纠偏，也不随本机换片/停止而中断——接收端会持续播放，直到你在菜单里点「停止投屏」或发起下一次投屏。本地保持播放但自动静音，点控制条「本地声音」可手动恢复。投屏中按钮变橙色，点击弹菜单：首项「停止投屏」，下面列设备（当前设备标注"投屏中"，点击可用本机当前内容重新投屏）。点「停止投屏」会向接收端发 Stop + ClearQueue + 空 URI 清空当前媒体（设备不支持的步骤自动跳过），发起下一次投屏前也会先清空上一接收端再推送新内容。

**投屏诊断**：投屏关键动作与接收端进度会写入 `%LOCALAPPDATA%\FlyFire DLAN Player\logs\cast.log`（每 15 秒只读巡检一次，不影响播放），用于排查接收端自行停止/进度异常。

## 发布

按版本号发布运行包，不交付单一 exe。每个版本发布到独立目录 `publish/<版本号>/`，历史版本不会被覆盖：

```bash
# 不带参数：读取 csproj 中的 <Version>（当前 0.0.30）
bash build/publish.sh

# 指定版本号发布
bash build/publish.sh 0.0.2

# 覆盖已存在的版本目录（需显式确认）
bash build/publish.sh 0.0.1 --force
```

产物包含应用运行文件 `FlyFireDlanPlayer.exe`、`Welcome.htm`、Logo 资源与 GPLv3 许可证声明；欢迎页版本号会同步为本次发布版本。

## 第三方组件

- libVLC 运行时（内含 FFmpeg 解码）：LGPL/GPL 插件按 GPLv3 整体履行义务
- LibVLCSharp / CommunityToolkit.Mvvm / Microsoft.Extensions.DependencyInjection
