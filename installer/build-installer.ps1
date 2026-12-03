# 构建 FlyFire DLAN Player 安装包（Inno Setup）
#
# 用法：
#   powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
#   ... -Version 0.0.38           指定版本（需 csproj 已同步版本号）
#   ... -SkipPublish              跳过 dotnet publish，直接用现有 publish\<版本> 目录
#   ... -SkipRedistCheck          跳过依赖安装器校验（离线构建时）
#
# 产物：dist\FlyFireDLANPlayer-<版本>-setup.exe
#
# 依赖安装器（.NET 10 桌面运行时、VC++ 2015-2022 x64）首次构建时自动下载到 installer\redist\，
# 之后复用；两者都会校验数字签名，签名不是 Microsoft / .NET 时直接中止，避免把被替换的安装器打进包里。

param(
    # 不传就自动读 csproj 的 <Version>：以前默认值写死 0.0.37，不带参数跑会拿错目录、
    # 打出文件名/安装目录/卸载项全错的包
    [string]$Version = "",
    [switch]$SkipPublish,
    [switch]$SkipRedistCheck
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$redist = Join-Path $PSScriptRoot 'redist'
$csprojPath = Join-Path $repo 'src\FlyFire.DlanPlayer\FlyFire.DlanPlayer.csproj'

if ([string]::IsNullOrWhiteSpace($Version)) {
    $projText = Get-Content -LiteralPath $csprojPath -Raw
    if ($projText -match '<Version>\s*([0-9]+(?:\.[0-9]+){1,3})\s*</Version>') {
        $Version = $Matches[1]
    } else {
        throw "未指定 -Version，且 csproj 里没有可用的 <Version> 节点：$csprojPath"
    }
    Write-Host "版本号取自 csproj：$Version"
}

$publishDir = Join-Path $repo "publish\$Version"
$distDir = Join-Path $repo 'dist'

# ---------------------------------------------------------------------------
# 1. 定位 Inno Setup 编译器
# ---------------------------------------------------------------------------
$isccCandidates = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
)
$iscc = $isccCandidates | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
if (-not $iscc) {
    throw "未找到 Inno Setup 6 的 ISCC.exe。请先安装：winget install --id JRSoftware.InnoSetup -e"
}
Write-Host "ISCC: $iscc"

# ---------------------------------------------------------------------------
# 2. 发布主程序（framework-dependent，运行时由安装包补齐）
# ---------------------------------------------------------------------------
if (-not $SkipPublish) {
    $dotnet = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
    if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }
    $csproj = $csprojPath

    # 发布目录必须先清空：dotnet publish -o 只覆盖同名文件，删掉的依赖、改名的资源
    # 会以旧文件形式留下来一起打进安装包（表现为"升级了但行为还是旧的"）
    if (Test-Path -LiteralPath $publishDir) {
        Write-Host "清理旧的发布目录：$publishDir"
        Remove-Item -LiteralPath $publishDir -Recurse -Force
    }

    Write-Host "发布 $Version -> $publishDir"
    & $dotnet publish $csproj -c Release `
        -p:Version=$Version -p:AssemblyVersion="$($Version).0" -p:FileVersion="$($Version).0" `
        -o $publishDir --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失败（退出码 $LASTEXITCODE）" }

    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination $publishDir -Force
    Copy-Item -LiteralPath (Join-Path $repo 'README.md') -Destination $publishDir -Force

    # 欢迎页/帮助页里的版本号同步
    foreach ($name in @('Welcome.htm', 'Help.htm')) {
        $file = Join-Path $publishDir $name
        if (Test-Path -LiteralPath $file) {
            $text = Get-Content -LiteralPath $file -Raw
            $text = [regex]::Replace($text, '(Ver：)\d+\.\d+\.\d+', { param($m) $m.Groups[1].Value + $Version })
            Set-Content -LiteralPath $file -Value $text -NoNewline -Encoding UTF8
        }
    }
}

if (-not (Test-Path -LiteralPath $publishDir)) {
    throw "发布目录不存在：$publishDir"
}

# ---------------------------------------------------------------------------
# 3. 准备随包依赖安装器（缺失则下载 + 校签名）
# ---------------------------------------------------------------------------
$deps = @(
    @{ File = 'windowsdesktop-runtime-10-win-x64.exe'; Url = 'https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe'; Signer = '.NET' },
    @{ File = 'vc_redist.x64.exe';                    Url = 'https://aka.ms/vs/17/release/vc_redist.x64.exe';        Signer = 'Microsoft' }
)

if (-not $SkipRedistCheck) {
    New-Item -ItemType Directory -Path $redist -Force | Out-Null
    $ProgressPreference = 'SilentlyContinue'

    foreach ($dep in $deps) {
        $path = Join-Path $redist $dep.File
        if (-not (Test-Path -LiteralPath $path)) {
            Write-Host "下载依赖安装器：$($dep.File)"
            Invoke-WebRequest -Uri $dep.Url -OutFile $path -TimeoutSec 600
        }

        $sig = Get-AuthenticodeSignature -LiteralPath $path
        $signer = $sig.SignerCertificate.Subject
        if ($sig.Status -ne 'Valid' -or $signer -notmatch [regex]::Escape($dep.Signer)) {
            throw "依赖安装器签名校验失败：$($dep.File)（状态=$($sig.Status)，签名者=$signer）"
        }
        Write-Host "  ✓ $($dep.File)  $([math]::Round((Get-Item -LiteralPath $path).Length/1MB,1)) MB  签名=$($dep.Signer)"
    }
}

# ---------------------------------------------------------------------------
# 4. 编译安装包
# ---------------------------------------------------------------------------
New-Item -ItemType Directory -Path $distDir -Force | Out-Null
$iss = Join-Path $PSScriptRoot 'FlyFireDLANPlayer.iss'

# 版本号写进 .iss 由 ISCC /D 覆盖更可靠，但 AppVersion 同时进了文件名与卸载项，
# 这里直接传参覆盖，避免两处手改不同步。
& $iscc "/DAppVersion=$Version" $iss
if ($LASTEXITCODE -ne 0) { throw "ISCC 编译失败（退出码 $LASTEXITCODE）" }

$setup = Join-Path $distDir "FlyFireDLANPlayer-$Version-setup.exe"
if (-not (Test-Path -LiteralPath $setup)) { throw "未生成安装包：$setup" }

$sizeMb = [math]::Round((Get-Item -LiteralPath $setup).Length / 1MB, 1)
$sig = Get-AuthenticodeSignature -LiteralPath $setup

Write-Host ""
Write-Host "安装包已生成：$setup"
Write-Host "体积：$sizeMb MB"
Write-Host "签名：$($sig.Status)$(if ($sig.Status -ne 'Valid') { ' —— 未签名，用户首次运行会看到 SmartScreen 提示' })"
Write-Host ""
Write-Host "静默安装示例："
Write-Host "  FlyFireDLANPlayer-$Version-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=`"install.log`""
