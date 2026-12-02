# 安装包（Inno Setup）

给 FlyFire DLAN Player 生成 Windows 安装程序，安装前自动检查运行环境，缺失的组件随包静默安装。

## 一键构建

```powershell
powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
```

可选参数：

| 参数 | 作用 |
|---|---|
| `-Version 0.0.38` | 指定版本（同时决定 `publish\<版本>` 与产物文件名） |
| `-SkipPublish` | 跳过 `dotnet publish`，直接用现有发布目录 |
| `-SkipRedistCheck` | 跳过依赖安装器下载与签名校验（离线构建） |

产物：`dist\FlyFireDLANPlayer-<版本>-setup.exe`（当前 0.0.37 约 111.6 MB）。

首次构建会自动下载两个官方依赖安装器到 `installer\redist\`（已被 .gitignore 忽略），并校验数字签名，签名不是 Microsoft / .NET 时直接中止。

## 目录

```
installer/
  FlyFireDLANPlayer.iss   安装脚本（环境检测、静默安装、卸载清理都在这里）
  build-installer.ps1     构建脚本：publish → 校验依赖 → ISCC → 产物
  lang/ChineseSimplified.isl  官方简体中文语言包（Inno 不自带）
  redist/                 随包依赖安装器（构建时下载）
  redist-test/            测试用假安装器 + dummy.cs，验证参数传递用
```

## 安装时的环境检查与静默安装

安装向导第一页就是「运行环境检查」，逐项列出：

| 检查项 | 判定依据 | 缺失时的处理 |
|---|---|---|
| .NET 10 桌面运行时 | `%ProgramFiles%\dotnet\shared\Microsoft.WindowsDesktop.App` 下存在 `10.*` 目录 | `windowsdesktop-runtime-10-win-x64.exe /install /quiet /norestart`；**失败则中止安装**（没有它程序起不来） |
| VC++ 2015-2022 x64 | `HKLM\...\VisualStudio\14.0\VC\Runtimes\x64` 的 `Installed = 1` | `vc_redist.x64.exe /install /quiet /norestart`；失败仅警告，不阻断 |
| libVLC 播放内核 | `%LOCALAPPDATA%\FlyFire DLAN Player\runtime\libvlc.dll` | 不随包分发（245 MB），由程序首次启动时自行下载，向导中明确提示 |

静默安装全部走 `SW_HIDE`，无弹窗；返回码 `0 / 1638（已装更高版本）/ 3010（需重启）` 都视为成功，`3010` 会标记为需要重启而不是报错。

## 静默安装 / 卸载

```powershell
# 安装（需管理员）
FlyFireDLANPlayer-0.0.37-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="install.log"

# 指定目录
... /DIR="D:\Apps\FlyFire DLAN Player"

# 卸载（会询问是否删除 %LOCALAPPDATA% 数据；静默时默认保留）
"%ProgramFiles%\FlyFire DLAN Player\unins000.exe" /VERYSILENT /SUPPRESSMSGBOXES
```

卸载默认保留 `%LOCALAPPDATA%\FlyFire DLAN Player`（libVLC 运行时、缓存、播放历史、设置），重装即可沿用；选「是」才会一并删除。

## 测试包（无需管理员即可验证全流程）

正式包是 `PrivilegesRequired=admin`，普通会话跑不了静默安装。用测试宏可以生成一个低权限、装到用户目录、并用假安装器模拟依赖缺失的包：

```powershell
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
& $iscc /DPrivileges=lowest /DRedistDir=redist-test /DForceMissingDeps=1 /DSetupSuffix=-test installer\FlyFireDLANPlayer.iss
```

`redist-test` 里的两个 exe 是 `dummy.cs` 编出来的空壳，只把收到的参数追加到 `args.log`，用来证明安装包确实传了 `/install /quiet /norestart`。

## 已知限制

- **安装包未做代码签名**：用户首次运行会看到 SmartScreen「未知发布者」，需要点「更多信息 → 仍要运行」。要消掉这条提示得买一张代码签名证书（约 ¥1000+/年，EV 证书还要硬件加密狗）。
- 安装需要管理员权限（写 Program Files + 装 .NET/VC++ 都要）。
- libVLC 未打进安装包：一是体积翻倍，二是它可以离线复用；如果要做**完全离线安装**，把 `runtime\` 目录打进包里、安装时复制到 `%LOCALAPPDATA%\FlyFire DLAN Player\runtime` 即可，改动很小。
