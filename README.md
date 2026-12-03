# FlyFire DLAN Player

[English](README.en.md) | **简体中文**

Windows 桌面端「局域网共享浏览 + 本地播放」双模播放器。

- 版本：**0.0.51**（未经许可不得升级到 1.0.0）
- 许可证：**GPLv3**（见 `LICENSE`）
- 技术栈：.NET 10 / WPF / C#，MVVM + DI，LibVLCSharp 绑定 libVLC 运行时

## 安装与分发

- 安装包由 **Inno Setup 6** 生成：`powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1`
- 产物：`dist\FlyFireDLANPlayer-<版本>-setup.exe`（约 112 MB，含依赖安装器）
- 安装向导第一步即「运行环境检查」：.NET 10 桌面运行时、VC++ 2015-2022 x64 若缺失，随包内置的官方安装器以 `/install /quiet /norestart` 静默安装，无弹窗；libVLC 播放内核仍由程序首次启动时下载
- 安装需管理员权限（`.NET`/`VC++` 均需写系统目录）；卸载默认保留本地数据，可选择一并删除
- 细节与测试包构建方法见 `installer\README.md`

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
- **HTML 使用说明书**：随包 `Help.htm`，工具栏右侧「帮助」菜单 →「使用说明书」用内嵌窗口离线查看（另含「关于」入口）
- **15 色主题**：工具栏右侧「◉ 主题」菜单即时切换全界面强调色（含所有按钮/图标/选中态），自动保存；设置页「外观」也可选
- **9 种界面语言**：简中/英/德/法/西/阿/日/韩/繁中，默认「跟随系统」按区域语言自动匹配，设置页「外观」可切换；阿拉伯文启用从右到左布局

### 0.0.51 新增（全屏浮层控制条 + 播放右键菜单）

- 新增：**全屏浮层控制条**——全屏时鼠标移到屏幕底部即浮出控制条（上一集/播放暂停/停止/下一集、进度、时长、音量、字幕菜单、退出全屏），鼠标离开约 2 秒自动收起；不再需要按 Esc 才能操作
- 新增：**播放右键菜单**——播放/全屏时在画面上点右键，可直接播放暂停、上下集、停止、后退 10 秒/前进 30 秒、倍速、字幕（外挂/字幕轨/延迟/双字幕）、音频输出、全屏切换、播放列表、设置
- 修复（技术性）：视频画面是 libVLC 的 HwndHost，同窗口内的 WPF 元素会被整块遮住；浮层控制条改用独立顶层 Popup 承载，才真正浮在画面上
- 修复（技术性）：右键菜单原先在鼠标钩子里立即弹出，随即被同一记右键消息当成「点到菜单外面」关掉；改为延后一拍再开，并换用支持二级子菜单的菜单样式（全局模板没有 `ItemsPresenter`，子菜单渲染不出来）
- 9 语种同步新增 `ExitFullscreen` / `SeekBack10` / `SeekForward30` 文案

### 0.0.50 修复（代码审查：界面卡死与静默失败）

- 修复：首次启动更新 libVLC 运行时、下载 AI 字幕模型时**在 UI 线程同步解压**（几十 MB / 上万个文件），窗口会"未响应"，用户强杀进程往往正落在替换运行时的中途；改为线程池解压
- 修复：`HelpTitle` 本地化键重复定义（后写者胜），帮助页 `<title>` 一直显示应用名而不是「使用说明书」；拆为 `HelpTitle`/`HelpHeading`
- 修复：打开已删除或已移走的文件毫无反应——启动参数在 `File.Exists` 判断处被丢弃、播放列表里的失效条目点开显示「正在播放」却永远 0:00；现在明确提示「文件不存在或已被移动：xxx」
- 修复：AI 字幕重采样每采样点分配一个 `byte[2]`，48 kHz 下每秒数万次分配压在 WASAPI 回调线程；改为直接写字节

### 0.0.49 修复（代码审查：稳定性与资源泄漏）

- 修复（**破坏性**）：libVLC 运行时更新以前「先清空目录再解压」，中途失败会毁掉本机唯一可用的运行时（表现为程序突然打不开任何视频）。现在解压到 `runtime.staging`，确认 `libvlc.dll` 存在后才与现役目录交换；失败时原运行时保留，上次中断的替换会在启动时自动还原
- 修复：AI 字幕启动失败时不再把半初始化的识别器/采集对象留在字段里，异常路径统一释放并复位
- 修复：第二条字幕支持 GBK/GB18030 自动识别（原按 UTF-8 硬读，国内 GBK 字幕满屏乱码）；顺序 BOM → 严格 UTF-8 → GB18030 → 宽松 UTF-8
- 修复：进程被强杀/断电后遗留的投屏切片（`cache\slices\slice_*.ts`，单个数百 MB）会在下次切片前自动清理（跳过在用的）
- 修复：「投屏」按钮搜索设备失败不再直落未处理异常弹「程序即将关闭」，只在状态栏提示
- 修复：媒体路径非法（含非法字符）不再抛异常；每部片子创建的 `Media` 包装对象用后释放，换片不再累计泄漏原生句柄

### 0.0.48 修复（字幕菜单崩溃）

- 修复：点「字幕」按钮必崩（`InvalidCastException: MS.Internal.NamedObject → System.Windows.Style`，随后附带一个空引用错误框）。根因是 `DarkSubmenuItem` 样式在自身 Setter 里用 `{StaticResource DarkSubmenuItem}` 自引用，样式定义期查不到自己，得到 `DependencyProperty.UnsetValue`；菜单生成项容器时被强制转成 `Style` 就抛在布局过程里
- 修复：自引用改用 `{DynamicResource DarkSubmenuItem}`（运行时解析）
- 健壮性：字幕/主题/倍速/音频输出四个菜单的构建统一 try/catch，搭不起来只在状态栏提示，不再连播放一起退出

### 0.0.47 新增（停止直改默认，改为如实引导 + 不再删 UserChoice）

- 修复（**破坏性**）：0.0.45–0.0.46 的「真正接管」会删掉指向别的播放器的 `FileExts\.ext\UserChoice`。Windows 会立刻按内置推荐重新生成它（Win11 24H2 还多一份带校验 Hash 的 `UserChoiceLatest`），结果是**原本指向本播放器的格式反而被锁回「媒体播放器」**——表现就是「`.mp4` 是飞火图标，`.mkv` 变回系统图标」。现在彻底不碰 `UserChoice`/`UserChoiceLatest`
- 变更：`TakeOverAll()` 只做三件安全的事——写 `HKCU\Software\Classes\.ext` 默认值（原值备份，撤销时还原）→ 登记 `RegisteredApplications` + `Capabilities` → `SHChangeNotify` 刷新图标缓存 → 打开 `ms-settings:defaultapps?registeredAppUser=FlyFire DLAN Player` 直达本程序页
- 变更：状态栏如实回显「当前 x/42 已生效」，并明确提示「在列表里把要用的格式逐条选成本播放器」，不再出现「提示成功但双击还是别的播放器」
- 变更：`--register-defaults` 只要注册表写入成功即返回 0（刚装好时生效数常为 0，不是失败），日志改为「写入默认关联候选：当前实际生效 N 个扩展名」
- 说明（为什么程序改不了默认）：Win10/11 的生效值由 `UserChoice`（内含系统校验 Hash，掺了不可知盐值）与 `UserChoiceLatest` 决定，第三方程序写不了、伪造不出来；`IApplicationAssociationRegistration.SetAppAsDefault` 在本机直接 `0xC0000005` 崩溃。唯一被微软支持的通路就是用户在系统页面点一次

### 0.0.46 新增（单实例：双击必定自动开播）

- 修复：程序已经在运行时，双击另一个视频会**再起一个进程**——两个实例启动时都要校验/解压 `runtime\libvlc`（先清空再解压），互相删对方的 `libvlc.dll`，结果新窗口不播放、正在播的那个还会崩。现在第一个进程持有命名互斥体并监听命名管道，后启动的实例只把文件路径转交过去、随后自己退出（转交超时/管道不可用才退回多开，不把用户堵在门外）
- 新增：转交过来的文件在已有窗口里**直接开播**，并把窗口从最小化还原、提到前台，不会再出现"窗口弹出来了但停在欢迎页"
- 工程：管道监听跑在线程池上，禁止碰 `Application`/`MainWindow` 这类 `DispatcherObject`（否则抛"另一个线程拥有该对象"），启动时先在 UI 线程取好 `Dispatcher`

### 0.0.45 新增（播放黑屏/卡死修复 + 默认关联接管）

- 修复（**致命，0.0.41 引入、0.0.42–0.0.44 一直存在**）：视频能读到时长、状态显示"正在播放"，但画面全黑/全白、时间永远 00:00，之后暂停拖动全卡死。根因是 `PlaybackService.BuildCore` 在 `mediaPlayer.Playing` 事件回调里**同步**调用 `ApplyAudioDevice` → `SetOutputDevice`，而 libVLC 的 `libvlc_audio_output_device_set` 要等音频输出线程，该线程此刻正等事件回调返回 → **死锁**。用户没选过音频设备时传 `""`，于是每个用户、每个文件都会踩。现改为：只有用户真的指定过设备才下发，且一律在 `Task.Run` 里延后 200ms、带内核代次与实例双重校验执行；`SetAudioDevice` 同样改为异步、120ms 延后下发；`StartMedia` 里原来的同步调用已删除
- 修复：默认关联改为写类默认值 + 删除指向别的程序的 `UserChoice` + 登记 `Capabilities`（**该删除策略在 0.0.47 被证明有害并已撤销**，见上）
- 新增：安装向导「文件关联」任务（默认勾选），安装完成后调用 `FlyFireDLANPlayer.exe --register-defaults` 静默完成接管（该开关只写注册表，不弹主窗口）
- 扩充：扩展名清单由 31 个增至 42 个（`.m4v .qt .mpe .m1v .m2v .mp2v .3g2 .mxf .wtv .dvr-ms .amv`），卸载脚本清单同步
- 实测（当时口径）：`--register-defaults` 报"已接管 42/42"，但关掉进程后系统重新生成 `UserChoice`，真实生效数会掉回去——正是 0.0.47 修的问题

### 0.0.44 新增（0.0.43 四次审查修复）

- 修复（**数据丢失**）：`history.json` / `playlist.json` 仍是裸 `File.WriteAllText`（先截断再写），进程被杀/断电落在中途就成半截 JSON，而 `Load()` 解析失败会静默回退空值——表现为"继续观看"和播放列表凭空消失。抽出 `JsonFileStore.WriteAtomic`（写 `.tmp` → `File.Replace`），settings/history/playlist 三处统一走原子写
- 修复（**闪退**）：语音字幕的 WASAPI 采集回调缺少异常保护，`Stop()` 里释放 `recognizer` 时与之竞态会抛 `ObjectDisposedException`，而该回调跑在采集线程上，异常直落 `AppDomain.UnhandledException` → 进程退出（"关字幕瞬间闪退"）。现改为：停用标志 + 先把 `recognizer` 引用摘掉、停录、再依次释放，回调整体 `try/catch` 只记日志
- 工程：README 版本行随发版同步

### 0.0.43 新增（0.0.42 三次审查修复）

- 修复（**双击误触**）：0.0.42 把双击计时提到全局钩子最前面，记录的是整个系统每一次左键——在别的程序里连点两下、切回播放器同一位置点一下，会被判成双击而误进全屏。改为只收取"命中窗口属于本进程"的点击（`WindowFromPoint` + `GetWindowThreadProcessId`），0.0.42 修的"后台激活点击漏记"依旧有效
- 修复：投屏巡检 `try` 包住整个 `while`，一次 `TimeoutException` 就让巡检线程永久退出、`cast.log` 再无记录——改为逐轮捕获、下一轮重试
- 新增：音频输出设备选择持久化到 `settings.json`（含启动 / 切解码器 / 切显卡 / EQ 重建内核后恢复），未起播时菜单也勾选上次的选择
- 工程：清掉 `IFileAssociationService.IsDefault` 死代码（统一用 `DefaultCoverage` 的 `(Matched, Total)`）
- 工程：README 版本行随发版同步

### 0.0.42 新增（0.0.41 二次审查修复）

按 `docs/code-review-0.0.41.md` 修掉 0.0.41 自己引入的回归，并清完全部 P2：

- 修复（**严重**）：复用 `HttpClient` 后仍每次请求改 `Timeout`，而 `HttpClient` 发过请求就锁死属性，第二次请求必抛 `InvalidOperationException` —— 表现为"投屏只能用一次、共享目录只能看一层"。改为客户端固定无限超时 + 每请求 `CancellationTokenSource` 控超时，超时给专门文案
- 修复（**严重**）：音频输出设备切换传了 `module=""`，而 libVLC 只有 `module=NULL` 才会立刻切设备（本机 libvlc 3.0.21 实测：`""` 返回 0 但设备不变，`NULL` 立即生效）——改为 `module=NULL`，`deviceId=""` 用于恢复系统默认
- 修复：设备发现每次刷新都新建并 Dispose `HttpClient`，而后台描述文件解析任务比方法活得久，被释放后全部失败、设备停在无 ControlURL 的占位状态——改为进程级复用客户端
- 修复：`doubleclick.log` 轮转要读全文 512 KB 再重写，且跑在全局鼠标钩子回调里，超过 `LowLevelHooksTimeout` 会被系统静默摘钩子（双击全屏从此失灵）——改为超限直接删除
- 修复：地址解析改用 `SendAsync` 后不再识别 HTTP 错误码，404/403 错误页被当正文解析——补 `EnsureSuccessStatusCode`
- 修复：「设为默认」在 Win10/11 上恒显示未生效（要求 31 个扩展名 UserChoice 全指向本程序）——改为按真实关联数回显「x/31」，部分生效也给明确提示
- 修复：窗口在后台时第一次点击不记时间戳，"点回窗口立刻双击画面"要双击两次才进全屏
- 修复：`contentFeatures` 对无协议名的格式输出空 `DLNA.ORG_PN=`，mp4 一律标 SD 档 profile——改为只在确定时输出 PN
- 修复：0 字节文件的 Range 请求回 206 却没有 `Content-Range`；`bytes=-0` 未按 416 处理
- 修复：`File.Replace` 失败（被占用/杀软锁定）时设置静默丢失——退回直接覆盖并记日志
- 修复：卸载额外清理 `UserChoice` 中指向本程序的残留，减少"卸载后双击媒体文件弹选择打开方式"
- 修复：共享翻页阈值与「每页条数」设置脱节（硬编码 200）
- 工程：README 版本行随发版同步；卸载脚本的扩展名清单加了与 `FileAssociationService.MediaExtensions` 同步的注释

### 0.0.41 新增（全量代码审查修复）

按 `docs/code-review-0.0.40.md` 的 P0/P1 逐条修：

- 修复：全局鼠标钩子在全系统每一次左键点击上都枚举子窗口、跑布局换算、写日志——现在先判前台窗口是否为主窗口，非本程序点击直接放行；`doubleclick.log` 改为只在判定成双击时写，并加 512 KB 轮转
- 修复：时长未知的网络流（直播/HLS）拖动进度条永远跳到 0 秒（注释写"不钳到 0"，代码却 `Clamp(value, 0, 0)`）
- 修复：UI 线程异常被无条件吞掉，程序带病继续跑——只吞 IO/取消/超时类可恢复异常，其余记为致命并提示退出；补 `TaskScheduler.UnobservedTaskException` 记录
- 修复：音频输出设备选择不生效——`libvlc_audio_output_device_set` 必须等音频输出创建后才接受，改为起播时与应用时各调一次
- 修复：HTTP `Range: bytes=-500`（要末尾 500 字节）被当成 `0-500`，渲染器拖到末尾拿到的是文件开头；起点越界改为返回 416
- 修复：本地分享缺 DLNA `transferMode.dlna.org` / `contentFeatures.dlna.org` 响应头，老电视会拒绝拉流
- 修复：DLNA 共享目录只取第一页，超过一页的条目静默消失——按 `StartingIndex` 自动翻页直到 `TotalMatches`
- 修复：SSDP 收包循环里串行下载设备描述文件（每台最多 4 秒），设备一多就错过后续响应（"刷新后设备变少"）——改为并发解析
- 修复：投屏/浏览/地址解析/字幕模型 4 处每次请求都新建 `HttpClient`，长时间使用把端口耗在 TIME_WAIT（"用久了投屏没反应"）——改为复用静态连接池
- 修复：文件关联「设为默认播放器」在 Win10/11 上不生效（`UserChoice` 带哈希，程序写不了）——改为如实判断真实默认程序并打开系统「默认应用」页，不再假装成功
- 修复：`settings.json` 非原子写入，崩溃/断电写一半会导致设置全部回落默认——改为临时文件 + `File.Replace`
- 修复：安装向导 libVLC 检测路径与实际布局（`runtime\libvlc\3.0.21\vlc-3.0.21\libvlc.dll`）不符，装好内核也显示"未下载"——改为递归查找
- 修复：卸载不清理 `HKCU\Software\Classes` 下的 ProgId 与 31 个扩展名的「打开方式」候选值
- 修复：`build-installer.ps1` 默认版本写死 0.0.37、`publish` 目录不清空（旧 DLL 被打进新包）、`auto-release.ps1` 用 `$LASTEXITCODE` 判断脚本成败（脚本 throw 不会设置它，构建失败也会照样发 Release）
- 工程：`AssemblyVersion` / `FileVersion` 由 `<Version>` 派生，版本号只维护一处

### 0.0.40 新增（安装向导与副屏双击修复）

- 修复：从副屏启动安装程序时，向导跳回主屏居中——改为取「光标所在显示器」（即用户启动安装程序的屏幕）居中摆放，`WizardForm.Position` 设为 `poDesigned` 防止 Inno 在显示时重新居中
- 修复：副屏播放时双击画面不进全屏——VLC 有两层窗口（外层 `VLC video main`、内层 `VLC video output`），原判定只匹配内层，视频尚未起第一帧或点击落在边框上时命中外层就失效；改为按前缀 `VLC video` 匹配
- 修复：双击判定改为「物理像素」双保险——枚举主窗口下 libVLC 画面子窗口的实际 `GetWindowRect` 矩形，与鼠标物理坐标直接比对，不再依赖 WPF 的 DIP 几何（副屏/混合 DPI 下 `TransformToAncestor` 会算偏）
- 修复：全屏时 libVLC 可能把画面窗口重挂成主窗口的 owned 弹出窗，根窗口判定增加 `GA_ROOTOWNER`，避免双击被误判为「不是主窗口」而丢弃
- 诊断日志 `doubleclick.log` 增加 `inVideoRect` / `videoRect` / `owner` 等坐标字段，便于继续定位多屏偏移

### 0.0.39 新增（双屏全屏修复）

- 修复：双屏下点全屏按钮，窗口被拉成「虚拟桌面」大小，画面横跨两块屏、主体跑到主屏、副屏露出一截——全屏定位改用 `MonitorFromWindow` 取窗口所在那块显示器的物理矩形，只铺满当前屏幕
- 修复：全屏时窗口尺寸被 WPF 布局回填覆盖，导致"点了全屏但没变化"——改为先按 DPI 换算写窗口属性，布局完成后再按物理像素校准一次
- 修复：副屏窗口最大化被限制成主屏尺寸（`WM_GETMINMAXINFO` 取的是主屏工作区），改为取窗口所在显示器的工作区
- 修复：双击画面在副屏/混合 DPI 下偶尔不进全屏——命中判定增加「点击窗口就是 VLC 画面窗口」的兜底，不再只依赖几何矩形
- 诊断日志 `doubleclick.log` 增加显示器矩形与视频面命中信息（`videoSurface`）

### 0.0.38 新增（代码审查修复）

- 修复：字幕菜单因分隔线触发全局 MenuItem 样式类型不匹配而打不开，三个子菜单（字幕轨/延迟/第二条字幕）项渲染不出来——改用支持二级子菜单的专用样式，分隔线以禁用项代替，双字幕入口现可正常使用
- 修复：切解码器/显卡、改 EQ、硬解回退重建内核后丢失静音/倍速/字幕轨/字幕延迟/外挂字幕/输出设备的问题（投屏中回退导致本地解除静音与电视同时出声、倍速显示与实播不符等）
- 修复：切语言后窗口标题、状态栏、空目录提示、投屏状态仍是旧语言；设置页语言下拉缺少「跟随系统」选项
- 修复：开播 700ms 内点停止后出现"幽灵续播"跳回断点；停止/换片后进度条被延迟回跳拉回旧位置；第二条字幕残留到下一部影片
- 修复：文件关联注册表操作在权限受限时抛异常、多次接管后「取消默认」回不到最初的程序；设置页显卡下拉保存后重开显示空白
- 修复：硬解回退看门狗在切片瞬间误判新媒体；播放服务回调线程空引用；`app.log` 无限增长；播放历史写盘失败时反复同步重试卡 UI；VTT 的 `mm:ss.mmm` 时间码被丢弃、重叠长字幕闪断
- 修正 0.0.37 发布包内 `Welcome.htm` / `Help.htm` 的中文乱码（发布脚本编码问题）

### 0.0.37 新增

- **文件关联**：启动时自动登记 `HKCU\Software\Classes\FlyFireDLANPlayer.Media` 与 29 种扩展名的 `OpenWithProgids`（双击时的「打开方式」里就有本播放器），不动用户现有默认程序；设置 →「播放与解码」底部可一键「设为默认播放器 / 取消默认」，接管前会备份原默认值，取消后原样还回去
- **双击/命令行打开**：程序启动时若有文件路径参数（Windows 双击媒体文件即如此），播放内核就绪后自动开播；首次启动正在下载 libVLC 时点开的文件会排队，不会丢
- 打开本地文件对话框的过滤器改为与文件关联共用同一份扩展名清单（此前只列 13 种，`.webm/.wmv/.rmvb/.m3u8` 等只能靠「所有文件」手动翻）
- 修复：关于窗口的版本行前缀在非中文界面仍显示中文「版本」；繁体中文「本機 AI 字幕」说明里残留一个简体字

### 0.0.36 新增

- **「继续观看」右栏面板**：工具栏「继续观看」按钮切换，列出最近 20 条断点（片名 + 「已看 44% · 看到 1:13:03 · 剩 1:30:05」+ 进度条），点条目直接续播（本地文件走本地序列、`http/https` 等网络源走网络序列，开播后自动跳回断点）；右侧 `×` 只删这条记录不动文件，「全部清空」沿用播放列表的两段式确认（5 秒内点第二次才生效）；与「播放列表」互斥，开播时自动收起
- 面板空态、条数与按钮文案随语言切换实时重算（9 语言）

### 0.0.35 新增

- **断点续播**：播放位置每 10 秒记入 `%LOCALAPPDATA%\FlyFire DLAN Player\history.json`，下次打开同一媒体自动跳回上次位置（起播后等时长就绪再 Seek，最多等 8 秒）；开头 5 秒内、距结尾 20 秒内不留断点，播完即清除；本地路径做大小写/分隔符归一化，`D:\a.mp4` 与 `d:/a.mp4` 视为同一片源；设置页「音频」可整体关闭
- **字幕菜单（控制条「字幕」）**：运行中加载外挂字幕（SRT / ASS / SSA / VTT，由 libVLC 直接渲染）、切换字幕轨（内嵌 + 外挂热加载后即时出现在列表）、字幕延迟 ±0.5 秒步进与归零
- **双字幕**：独立加载第二条字幕（SRT/VTT/ASS），由 WPF 叠加层自行绘制（ASS 花字被剥成纯文本），与 AI 字幕互不影响、可同时显示，适合外语片对照；支持显示/隐藏与移除
- **硬解自动回退**：开播 6 秒后巡检视频输出，或解码直接报错时，按 `d3d11va → dxva2 → none` 自动降级并回到原播放点续播（每部片最多降两档），新模式回写设置并同步界面；纯音频文件不会误触发
- **音频均衡器 / 音量标准化**：6 组预设（平坦/流行/摇滚/古典/人声/低音增强，对应 libVLC 固定 10 段）+ 音量标准化开关，走 `--audio-filter=equalizer,normvol`；切换后重建内核并回到原进度
- **切解码器不丢进度**：设置页「播放与解码」切换硬解/显卡后，按原位置继续播放（此前会回到开头）
- **诊断日志**：硬解回退等非投屏事件写入 `logs/app.log`，与投屏用的 `cast.log` 分开
- **修复：切换语言后欢迎页 Logo 变破图**。欢迎页原先用 `NavigateToString` 渲染，内存文档没有基址，`Assets/Logo.png` 相对路径必然取不到；现改为按语言落盘到 `%LOCALAPPDATA%\FlyFire DLAN Player\pages\welcome-<语言>.html`（Logo 复制到同级 `Assets\`）再用文件 URI 导航，落盘失败才回退到把 Logo 内联成 data URI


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
# 不带参数：读取 csproj 中的 <Version>（当前 0.0.34）
bash build/publish.sh

# 指定版本号发布
bash build/publish.sh 0.0.2

# 覆盖已存在的版本目录（需显式确认）
bash build/publish.sh 0.0.1 --force
```

产物包含应用运行文件 `FlyFireDLANPlayer.exe`、`Welcome.htm`、Logo 资源与 GPLv3 许可证声明；欢迎页版本号会同步为本次发布版本。

### 自动发布

`tools\auto-release.ps1` 把「比对版本 → 提交推送 → 编译安装包 → 发布 GitHub Release」串成一条命令，幂等，可反复运行：

```powershell
# 有新版就发布，已发布过则直接退出
powershell -NoProfile -ExecutionPolicy Bypass -File tools\auto-release.ps1

# 只输出结论，不提交、不构建、不发布
powershell -NoProfile -ExecutionPolicy Bypass -File tools\auto-release.ps1 -DryRun
```

是否发布只取决于一件事：csproj 里的 `<Version>` 在 GitHub 上是否已有同名 Release。版本号低于线上最新版时默认拒绝发布（防降级），加 `-Force` 才覆盖重建。并发由 `dist\.auto-release.lock` 互斥，全过程日志写入 `dist\auto-release.log`。

前提：`git` 与 `gh` 在 PATH、`gh auth login` 已完成、本机装有 .NET SDK 10 与 Inno Setup 6。发布未提交的改动会先自动提交（提交信息「自动发布：<版本> 构建前快照」），因此不要在需要人工审阅的改动上直接运行。

## 第三方组件

- libVLC 运行时（内含 FFmpeg 解码）：LGPL/GPL 插件按 GPLv3 整体履行义务
- LibVLCSharp / CommunityToolkit.Mvvm / Microsoft.Extensions.DependencyInjection

## 许可证

Copyright (C) 2026 HiyouHe

本项目以 **GNU General Public License v3.0** 发布，全文见 [`LICENSE`](LICENSE)。

你可以自由运行、学习、修改和再分发本程序；但修改后的衍生作品必须以同样的 GPLv3 许可开源，并向接收者提供完整源码。商业使用同样被允许，只需遵守上述条款。

- 源码仓库：<https://github.com/HiyouHe/FlyFire-DLAN-Player>
- 问题反馈：<https://github.com/HiyouHe/FlyFire-DLAN-Player/issues>
- 程序不自带播放内核：首次启动会联网下载 libVLC 运行时（多源并发 + SHA256 校验），因此分发安装包不承担 libVLC 的再分发义务
