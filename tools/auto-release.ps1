<#
.SYNOPSIS
    FlyFire DLAN Player 自动发布：版本号比对 → 提交推送 → 构建安装包 → 发布 GitHub Release。

.DESCRIPTION
    幂等脚本，可反复运行。判断依据只有一条：csproj 里的 <Version> 是否已经存在同名 Release。
    - 已有同名 Release：什么都不做，直接退出（退出码 0）。
    - 版本低于线上最新版：拒绝降级发布，退出码 2。
    - 无 Release 且版本更高：提交并推送改动、编译安装包、创建 Release 并上传附件。

.PARAMETER Force
    即使版本不高于线上最新版，也强制重新构建并重建同名 Release。

.PARAMETER DryRun
    只做检查与版本比对并打印结论，不提交、不构建、不发布。

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\auto-release.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\auto-release.ps1 -DryRun
#>

[CmdletBinding()]
param(
    [switch]$Force,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$repoSlug = 'HiyouHe/FlyFire-DLAN-Player'
$distDir = Join-Path $repo 'dist'
$lockFile = Join-Path $distDir '.auto-release.lock'

New-Item -ItemType Directory -Path $distDir -Force | Out-Null
$logFile = Join-Path $distDir 'auto-release.log'

function Write-Log {
    param([string]$Message, [string]$Level = 'INFO')
    $line = '[{0}] [{1}] {2}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Level, $Message
    Write-Host $line
    Add-Content -LiteralPath $logFile -Value $line -Encoding UTF8
}

function Fail {
    param([string]$Message, [int]$Code = 1)
    Write-Log $Message 'ERROR'
    Remove-Item -LiteralPath $lockFile -Force -ErrorAction SilentlyContinue
    exit $Code
}

# ---------------------------------------------------------------------------
# 0. 并发锁：同一时间只允许一个实例在跑
# ---------------------------------------------------------------------------
if (Test-Path -LiteralPath $lockFile) {
    $age = (Get-Date) - (Get-Item -LiteralPath $lockFile).LastWriteTime
    if ($age.TotalMinutes -lt 120) {
        Write-Log "已有发布进程在运行（锁文件 $([math]::Round($age.TotalMinutes,1)) 分钟前创建），本次跳过。"
        exit 0
    }
    Write-Log '发现过期的锁文件，清理后继续。' 'WARN'
    Remove-Item -LiteralPath $lockFile -Force -ErrorAction SilentlyContinue
}
Set-Content -LiteralPath $lockFile -Value "$PID" -Encoding ASCII

try {

# ---------------------------------------------------------------------------
# 1. 环境：git / gh 必须在 PATH
# ---------------------------------------------------------------------------
foreach ($p in @('C:\Users\Acer\Local\PortableGit\cmd', 'C:\Users\Acer\Local\gh\bin')) {
    if ((Test-Path -LiteralPath $p) -and ($env:Path -notlike "*$p*")) { $env:Path = "$p;$env:Path" }
}
$gh = 'C:\Users\Acer\Local\gh\bin\gh.exe'
if (-not (Test-Path -LiteralPath $gh)) { $gh = 'gh' }

if (-not (Get-Command git -ErrorAction SilentlyContinue)) { Fail '未找到 git，请检查 PATH。' }
if (-not (Get-Command $gh -ErrorAction SilentlyContinue) -and $gh -ne 'gh') { Fail '未找到 gh，请检查 PATH。' }

# gh 的登录态存在 Windows 凭据管理器（keyring）里，会不定时失效（表现为 release create 返回 404）。
# git 自己用的那份令牌通常还活着，拿它兜底，避免"代码推上去了但 Release 建不出来"。
$prevEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
$null = & $gh auth token 2>$null
$ghTokenOk = ($LASTEXITCODE -eq 0)
$ErrorActionPreference = $prevEap
if (-not $ghTokenOk) {
    $cred = "protocol=https`nhost=github.com`n`n" | git credential fill 2>&1
    $fallback = ($cred | Select-String '^password=').Line -replace '^password=', ''
    if ([string]::IsNullOrWhiteSpace($fallback)) {
        Fail 'gh 未登录，且从 git 凭据管理器也拿不到令牌。请先运行：gh auth login'
    }
    $env:GH_TOKEN = $fallback.Trim()
    Write-Log 'gh 登录态失效，已临时改用 git 凭据管理器中的令牌（GH_TOKEN）。建议之后重跑 gh auth login。' 'WARN'
}

Set-Location -LiteralPath $repo

# ---------------------------------------------------------------------------
# 2. 读取当前版本
# ---------------------------------------------------------------------------
$csproj = Join-Path $repo 'src\FlyFire.DlanPlayer\FlyFire.DlanPlayer.csproj'
if (-not (Test-Path -LiteralPath $csproj)) { Fail "找不到工程文件：$csproj" }
$raw = Get-Content -LiteralPath $csproj -Raw
if ($raw -notmatch '<Version>\s*([0-9]+(?:\.[0-9]+){1,3})\s*</Version>') { Fail 'csproj 中没有找到 <Version> 节点。' }
$version = $Matches[1]
Write-Log "当前项目版本：$version"

# ---------------------------------------------------------------------------
# 3. 比对线上 Release
# ---------------------------------------------------------------------------
$prevEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
$json = & $gh release list --repo $repoSlug --limit 100 --json tagName 2>&1
$listCode = $LASTEXITCODE
$ErrorActionPreference = $prevEap
if ($listCode -ne 0) { Fail "查询 GitHub Release 失败：$json" }

$tags = @()
if ($json) { $tags = ($json | ConvertFrom-Json) | ForEach-Object { $_.tagName } }
$versions = $tags | Where-Object { $_ -match '^v?\d+(\.\d+){1,3}$' } | ForEach-Object { [version]($_ -replace '^v', '') } | Sort-Object

$publishedSame = $tags -contains "v$version"
$latest = if ($versions) { ($versions | Select-Object -Last 1) } else { $null }

if ($publishedSame -and -not $Force) {
    Write-Log "v$version 已存在 Release，本次无需发布。"
    exit 0
}
if ($latest -and ([version]$version -lt $latest) -and -not $Force) {
    Write-Log "当前版本 $version 低于线上最新版 $latest，已停止（避免降级发布）。如需强制，加 -Force。" 'WARN'
    exit 2
}
Write-Log "线上最新版：$(if ($latest) { $latest.ToString() } else { '无' })；需要发布：v$version"

if ($DryRun) {
    Write-Log 'DryRun：检查完成，未执行任何写操作。'
    exit 0
}

# ---------------------------------------------------------------------------
# 4. 提交并推送未提交的改动
# ---------------------------------------------------------------------------
$status = git status --porcelain
if ($status) {
    $changed = ($status | Measure-Object).Count
    Write-Log "工作区有 $changed 项改动，自动提交。"
    git add -A
    git commit -q -m "自动发布：$version 构建前快照" -m "由 tools\auto-release.ps1 于 $(Get-Date -Format 'yyyy-MM-dd HH:mm') 自动提交。"
    if ($LASTEXITCODE -ne 0) { Fail '自动提交失败。' }
}

$branch = (git rev-parse --abbrev-ref HEAD).Trim()
$pushed = $false
for ($i = 1; $i -le 3; $i++) {
    Write-Log "推送 $branch 到 origin（第 $i 次）"
    # 原生命令的 stderr 在 $ErrorActionPreference='Stop' 下会变成终止性错误，这里临时放开
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    git push origin "HEAD:$branch" 2>&1 | ForEach-Object { Write-Log $_ }
    $pushCode = $LASTEXITCODE
    $ErrorActionPreference = $prevEap
    if ($pushCode -eq 0) { $pushed = $true; break }
    Start-Sleep -Seconds 20
}
if (-not $pushed) { Fail '推送失败：github.com 无法连通。请检查 hosts 里的 github.com 是否仍指向可用 IP。' }

# ---------------------------------------------------------------------------
# 5. 构建安装包
# ---------------------------------------------------------------------------
Write-Log '开始构建安装包…'
$builder = Join-Path $repo 'installer\build-installer.ps1'
$prevEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
$buildOk = $true
$buildErr = ''
try {
    & $builder -Version $version 2>&1 | ForEach-Object { Write-Log $_ }
    # 关键：脚本里 throw 不会设置 $LASTEXITCODE，读它是读到上一条原生命令的旧值，
    # 会出现"构建失败但照样发 Release"。这里用 $? / 异常判断，$LASTEXITCODE 只作补充。
    if (-not $?) { $buildOk = $false; $buildErr = '脚本报告失败' }
    elseif ($LASTEXITCODE -ne $null -and $LASTEXITCODE -ne 0) { $buildOk = $false; $buildErr = "退出码 $LASTEXITCODE" }
}
catch {
    $buildOk = $false
    $buildErr = $_.Exception.Message
}
$ErrorActionPreference = $prevEap
if (-not $buildOk) { Fail "安装包构建失败（$buildErr）。" }

$setup = Join-Path $distDir "FlyFireDLANPlayer-$version-setup.exe"
if (-not (Test-Path -LiteralPath $setup)) { Fail "未生成安装包：$setup" }
$sizeMb = [math]::Round((Get-Item -LiteralPath $setup).Length / 1MB, 1)
$sha256 = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLower()
Write-Log "安装包就绪：$sizeMb MB  sha256=$sha256"

# ---------------------------------------------------------------------------
# 6. 生成 Release 说明并发布
# ---------------------------------------------------------------------------
# 先同步一次 tag，否则本地缺 tag 时 vX..HEAD 会报 ambiguous argument
$prevEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
git fetch --tags --quiet 2>$null
$ErrorActionPreference = $prevEap

$prevTag = $tags | Where-Object { $_ -ne "v$version" } | Select-Object -First 1
$commits = @()
if ($prevTag) {
    $ErrorActionPreference = 'Continue'
    $commits = git log --no-merges --pretty=format:'- %s' "$prevTag..HEAD" 2>$null
    $ErrorActionPreference = $prevEap
}
if (-not $commits) {
    $ErrorActionPreference = 'Continue'
    $commits = git log --no-merges --max-count=20 --pretty=format:'- %s' 2>$null
    $ErrorActionPreference = $prevEap
}
if (-not $commits) { $commits = '- 版本更新' }
# 自动提交产生的快照提交不进发布说明
$commits = $commits | Where-Object { $_ -notmatch '自动发布：' }
if (-not $commits) { $commits = '- 版本更新' }

$notes = @"
## 版本 $version

### 本次改动
$($commits -join "`n")

### 安装
1. 下载下方 `FlyFireDLANPlayer-$version-setup.exe`。
2. 向导首屏会自动检查运行环境：缺少 .NET 10 桌面运行时将静默安装（失败则中止）；缺少 VC++ 运行库将静默安装（失败仅提示）。
3. 播放内核 libVLC 不打进安装包，首次启动时联网下载（多路镜像 + SHA256 校验），可随时重下。

### 校验
- 文件大小：$sizeMb MB
- SHA256：`$($sha256)`

### 已知限制
- 安装包未做代码签名，Windows SmartScreen 会提示"未知发布者"，选择"仍要运行"即可。
- 仅支持 Windows 10 1809+ / Windows 11 x64。

---
本版本遵循 GPL-3.0 许可发布，源码见 [仓库](https://github.com/$repoSlug)。
"@

$notesFile = Join-Path $distDir "release-notes-$version.md"
Set-Content -LiteralPath $notesFile -Value $notes -Encoding UTF8 -NoNewline

Write-Log "创建 Release v$version …"
$prevEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
& $gh release create "v$version" $setup --repo $repoSlug --title "$version" --notes-file $notesFile 2>&1 | ForEach-Object { Write-Log $_ }
$relCode = $LASTEXITCODE
$ErrorActionPreference = $prevEap
if ($relCode -ne 0) { Fail "创建 Release 失败（退出码 $relCode）。安装包已在 $setup，可手工补发。" }

Write-Log "发布完成：https://github.com/$repoSlug/releases/tag/v$version"

} finally {
    Remove-Item -LiteralPath $lockFile -Force -ErrorAction SilentlyContinue
}
