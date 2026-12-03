; ============================================================================
;  FlyFire DLAN Player —— Inno Setup 安装脚本
;  构建：installer\build-installer.ps1（或直接 ISCC.exe installer\FlyFireDLANPlayer.iss）
;
;  安装时的运行环境策略：
;    · .NET 10 桌面运行时  缺失 → 静默安装随包内置的官方安装器（失败则中止安装）
;    · VC++ 2015-2022 x64  缺失 → 静默安装随包内置的官方安装器（失败仅警告，不阻断）
;    · libVLC 播放内核      不打包（245MB），由程序首次启动时自行下载，安装向导里明确提示
; ============================================================================

#define AppName        "FlyFire DLAN Player"
#define AppShortName   "FlyFireDLANPlayer"
#define AppPublisher   "FlyFire"
#define AppExeName     "FlyFireDLANPlayer.exe"

; 以下宏可用 ISCC 命令行 /D 覆盖（build-installer.ps1 会传 /DAppVersion=<版本>）
#ifndef AppVersion
  #define AppVersion "0.0.37"
#endif
#define PublishDir     "..\publish\" + AppVersion

; 构建「测试包」时另用：免提权、装到用户目录、带假依赖安装器
#ifndef RedistDir
  #define RedistDir "redist"
#endif
#ifndef Privileges
  #define Privileges "admin"
#endif
#ifndef SetupSuffix
  #define SetupSuffix ""
#endif

[Setup]
AppId={{8F3A2E1C-5B47-4C2B-9A11-6D0F5C7E9B21}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
VersionInfoVersion={#AppVersion}
VersionInfoDescription={#AppName} 安装程序
VersionInfoProductName={#AppName}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputDir=..\dist
OutputBaseFilename={#AppShortName}-{#AppVersion}-setup{#SetupSuffix}
SetupIconFile=..\src\FlyFire.DlanPlayer\Assets\Logo.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName} {#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; 不弹「选择安装语言」对话框：它由 Inno 在向导之前创建，固定居中到主屏，
; 双屏下从副屏启动会先闪一下主屏。关掉后按系统区域自动选语言（简中/英文）。
ShowLanguageDialog=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
PrivilegesRequired={#Privileges}
CloseApplications=yes
RestartApplications=no
AllowNoIcons=yes

[Languages]
Name: "zh"; MessagesFile: "lang\ChineseSimplified.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

; 安装包自定义文案：默认语言(zh) + 英文(en)各一份，避免英文系统下出现中文
[CustomMessages]
zh.TaskDefaultAssoc=把视频和音频文件默认交给飞火播放器打开（接管 .mp4/.mkv/.rmvb 等全部支持格式）
en.TaskDefaultAssoc=Open video and audio files with FlyFire DLAN Player by default (covers .mp4/.mkv/.rmvb and all supported formats)
zh.TaskFileAssocGroup=文件关联:
en.TaskFileAssocGroup=File associations:
zh.DepsTitle=检测结果
en.DepsTitle=Check results
zh.DotNetOk=✓ .NET 10 桌面运行时：已安装
en.DotNetOk=✓ .NET 10 Desktop Runtime: installed
zh.DotNetMissing=✗ .NET 10 桌面运行时：未安装 —— 安装时会自动静默安装（约 57 MB）
en.DotNetMissing=✗ .NET 10 Desktop Runtime: not installed — will be installed silently (about 57 MB)
zh.VcOk=✓ Microsoft Visual C++ 2015-2022 (x64)：已安装
en.VcOk=✓ Microsoft Visual C++ 2015-2022 (x64): installed
zh.VcMissing=✗ Microsoft Visual C++ 2015-2022 (x64)：未安装 —— 安装时会自动静默安装（约 24 MB）
en.VcMissing=✗ Microsoft Visual C++ 2015-2022 (x64): not installed — will be installed silently (about 24 MB)
zh.VlcOk=✓ libVLC 播放内核：已存在于本机缓存
en.VlcOk=✓ libVLC playback core: found in the local cache
zh.InstallingDotNet=正在静默安装 .NET 10 桌面运行时，请稍候（约 1-2 分钟）…
en.InstallingDotNet=Installing the .NET 10 Desktop Runtime, please wait (about 1-2 minutes)…
zh.InstallingVc=正在静默安装 Microsoft Visual C++ 运行库，请稍候…
en.InstallingVc=Installing the Microsoft Visual C++ runtime, please wait…
zh.EnvPageTitle=运行环境检查
en.EnvPageTitle=Runtime check
zh.EnvPageDesc=安装程序已检查本机是否具备运行所需的组件，缺失项会在安装过程中自动静默安装。
en.EnvPageDesc=Setup checked the components needed to run the player; anything missing is installed silently during setup.
zh.VlcMissing=· libVLC 播放内核：未下载。这部分约 245 MB，不随安装包分发，程序首次启动时自动下载（需联网）；下载一次后长期有效。
en.VlcMissing=· libVLC playback core: not downloaded yet. About 245 MB, not bundled with setup; it is downloaded on first launch (needs internet) and then reused.
zh.SilentHint=静默安装会以管理员权限运行官方安装器，全程无弹窗、不重启系统。
en.SilentHint=Silent installation runs the official installers with administrator rights: no prompts, no reboot.
zh.RebootHint=若系统提示需要重启完成 .NET 安装，重启后再运行本程序即可。
en.RebootHint=If Windows asks for a restart to finish the .NET installation, restart and then run the player.
zh.DotNetExecFail=无法启动 .NET 桌面运行时安装程序，请检查是否有安全软件拦截。
en.DotNetExecFail=Cannot start the .NET Desktop Runtime installer; check whether security software is blocking it.
zh.DotNetInstallFail=安装 .NET 10 桌面运行时失败（错误码 %1）。请手动安装后重新运行本安装程序。
en.DotNetInstallFail=Installing the .NET 10 Desktop Runtime failed (error code %1). Install it manually and run setup again.
zh.DotNetNotDetected=已运行 .NET 10 桌面运行时安装程序，但未检测到安装结果，安装无法继续。
en.DotNetNotDetected=The .NET 10 Desktop Runtime installer ran but the installation was not detected; setup cannot continue.
zh.ReadyRuntime=运行环境：
en.ReadyRuntime=Runtimes:
zh.ReadyDotNet=.NET 10 桌面运行时：
en.ReadyDotNet=.NET 10 Desktop Runtime: 
zh.ReadyVc=Visual C++ 2015-2022 x64：
en.ReadyVc=Visual C++ 2015-2022 x64: 
zh.ReadyVlc=libVLC 播放内核：
en.ReadyVlc=libVLC playback core: 
zh.Ready=就绪
en.Ready=ready
zh.ReadyAuto=将在安装时自动安装
en.ReadyAuto=will be installed during setup
zh.ReadyVlcCached=本机已有缓存
en.ReadyVlcCached=cached on this PC
zh.ReadyVlcDownload=首次启动时自动下载（约 245 MB，需联网）
en.ReadyVlcDownload=downloaded on first launch (about 245 MB, needs internet)
zh.TaskbarHint=安装完成后会自动启动一次，任务栏上就能看到图标；想让它常驻，右键任务栏上的图标选「固定到任务栏」。
en.TaskbarHint=The app starts once after setup, so its icon appears on the taskbar. To keep it there, right-click the icon and choose "Pin to taskbar".
zh.TaskbarLocked=Windows 10/11 禁止安装程序自动把图标钉到任务栏（系统限制），只能由你自己右键固定一次。
en.TaskbarLocked=Windows 10/11 does not let a setup program pin its icon to the taskbar; pinning has to be done once by you via right-click.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
; 默认勾选：安装/升级完成后把视频和音频文件的默认打开方式交给本播放器（安装时也可取消勾选）
Name: "defaultassoc"; Description: "{cm:TaskDefaultAssoc}"; GroupDescription: "{cm:TaskFileAssocGroup}"

[Files]
; 主程序（framework-dependent 发布产物，不含 .pdb）
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

; 依赖安装器：只在需要时释放到临时目录，安装完即删
Source: "{#RedistDir}\windowsdesktop-runtime-10-win-x64.exe"; DestDir: "{tmp}"; Flags: dontcopy deleteafterinstall
Source: "{#RedistDir}\vc_redist.x64.exe"; DestDir: "{tmp}"; Flags: dontcopy deleteafterinstall

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
; 接管默认关联：写类默认值 + 清掉指向别的播放器的 UserChoice + 登记「默认应用」条目
Filename: "{app}\{#AppExeName}"; Parameters: "--register-defaults"; Flags: runhidden waituntilterminated; Tasks: defaultassoc
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(AppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
var
  EnvPage: TWizardPage;
  DotNetLabel: TNewStaticText;
  VcLabel: TNewStaticText;
  VlcLabel: TNewStaticText;
  VcInstallFailed: Boolean;
  { 以下两项只在测试包（/DForceMissingDeps）中存在，用于模拟「缺失 → 静默安装 → 复检」全流程 }
  #ifdef ForceMissingDeps
  PendDotNet: Boolean;
  PendVc: Boolean;
  #endif

const
  { 界面文案统一走 [CustomMessages]，这里只留内部用的空占位，避免中英混排 }
  DotNetDownloadHint = '';
  VcDownloadHint     = '';

{ ---------- 运行环境检测 ---------- }

function InitializeSetup(): Boolean;
begin
  #ifdef ForceMissingDeps
    PendDotNet := True;
    PendVc := True;
  #endif
  Result := True;
end;

function IfThenStr(Condition: Boolean; const IfTrue, IfFalse: String): String;
begin
  if Condition then
    Result := IfTrue
  else
    Result := IfFalse;
end;

{ 在 %ProgramFiles%\dotnet\shared\Microsoft.WindowsDesktop.App 下找 10.x 版本目录 }
function HasDotNet10Under(const Root: String): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if not DirExists(Root) then
    Exit;
  if FindFirst(AddBackslash(Root) + '*', FindRec) then
  try
    repeat
      if ((FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0) and
         (Pos('10.', FindRec.Name) = 1) then
      begin
        Result := True;
        Exit;
      end;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end;
end;

function IsDotNetDesktopRuntime10Installed(): Boolean;
begin
  Result := HasDotNet10Under(ExpandConstant('{commonpf}\dotnet\shared\Microsoft.WindowsDesktop.App'))
         or HasDotNet10Under(ExpandConstant('{commonpf32}\dotnet\shared\Microsoft.WindowsDesktop.App'));
end;

{ VC++ 2015-2022 x64 运行库：官方安装器写的注册表标志 }
function IsVCRedistX64Installed(): Boolean;
var
  Installed: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM64,
              'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Installed', Installed)
            and (Installed = 1);
end;

{ libVLC 播放内核由程序自行下载到 %LOCALAPPDATA%\runtime\libvlc\<版本>\vlc-<版本>\libvlc.dll，
  以前只查 runtime\libvlc.dll 与 runtime\libvlc\libvlc.dll 两个固定路径，
  实际布局带了两级版本子目录，导致已经装好内核的机器仍显示"未下载"。
  这里按有限深度递归查找。 }
function HasLibvlcUnder(Root: String; Depth: Integer): Boolean;
var
  FindRec: TFindRec;
  Child: String;
begin
  Result := False;
  if (Depth < 0) or (not DirExists(Root)) then
    Exit;

  if FileExists(AddBackslash(Root) + 'libvlc.dll') then
  begin
    Result := True;
    Exit;
  end;

  if FindFirst(AddBackslash(Root) + '*', FindRec) then
  try
    repeat
      if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        if (FindRec.Name <> '.') and (FindRec.Name <> '..') then
        begin
          Child := AddBackslash(Root) + FindRec.Name;
          if HasLibvlcUnder(Child, Depth - 1) then
          begin
            Result := True;
            Exit;
          end;
        end;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end;
end;

function HasVlcRuntime(): Boolean;
begin
  Result := HasLibvlcUnder(ExpandConstant('{localappdata}\FlyFire DLAN Player\runtime'), 3);
end;

function IsDotNetReady(): Boolean;
begin
  { 测试包用 /DForceMissingDeps 模拟「一开始缺失」，装完置为就绪 }
  #ifdef ForceMissingDeps
    if PendDotNet then
    begin
      Result := False;
      Exit;
    end;
  #endif
  Result := IsDotNetDesktopRuntime10Installed();
end;

function IsVcReady(): Boolean;
begin
  #ifdef ForceMissingDeps
    if PendVc then
    begin
      Result := False;
      Exit;
    end;
  #endif
  Result := IsVCRedistX64Installed();
end;

{ ---------- 自定义「运行环境」页 ---------- }

{ ---------- 多显示器：把向导摆到鼠标所在的那块屏幕 ---------- }
{ Inno 默认把向导居中到主屏，双屏下从副屏启动安装会“跳回主屏”。
  Pascal Script 不支持把 POINT 结构体按值传给 DLL，这里把 x/y 打包进 Int64，
  与 x86 stdcall 下 POINT（两个 LongInt）的栈布局一致，再交给 MonitorFromPoint。 }

type
  TCursorPoint = record
    X: LongInt;
    Y: LongInt;
  end;
  TMonitorRect = record
    Left: LongInt;
    Top: LongInt;
    Right: LongInt;
    Bottom: LongInt;
  end;
  TMonitorInfoRec = record
    cbSize: DWORD;
    rcMonitor: TMonitorRect;
    rcWork: TMonitorRect;
    dwFlags: DWORD;
  end;

function GetCursorPos(var APoint: TCursorPoint): Boolean;
  external 'GetCursorPos@user32.dll stdcall';
function MonitorFromPoint(APoint: Int64; dwFlags: DWORD): THandle;
  external 'MonitorFromPoint@user32.dll stdcall';
function GetMonitorInfo(hMonitor: THandle; var AMonitorInfo: TMonitorInfoRec): Boolean;
  external 'GetMonitorInfoW@user32.dll stdcall';

var
  CursorPt: TCursorPoint;

procedure PlaceWizardOnCursorMonitor();
var
  Pt64: Int64;
  HMon: THandle;
  Info: TMonitorInfoRec;
  MonW, MonH, NewLeft, NewTop: Integer;
begin
  if not GetCursorPos(CursorPt) then
    Exit;

  Pt64 := CursorPt.X + CursorPt.Y * 4294967296;
  HMon := MonitorFromPoint(Pt64, 2);
  if HMon = 0 then
    Exit;

  Info.cbSize := SizeOf(Info);
  if not GetMonitorInfo(HMon, Info) then
  begin
    Log('PlaceWizard: GetMonitorInfo 失败');
    Exit;
  end;

  MonW := Info.rcMonitor.Right - Info.rcMonitor.Left;
  MonH := Info.rcMonitor.Bottom - Info.rcMonitor.Top;
  NewLeft := Info.rcMonitor.Left + ((MonW - WizardForm.Width) div 2);
  NewTop := Info.rcMonitor.Top + ((MonH - WizardForm.Height) div 2);
  if NewLeft < Info.rcMonitor.Left then
    NewLeft := Info.rcMonitor.Left;
  if NewTop < Info.rcMonitor.Top then
    NewTop := Info.rcMonitor.Top;

  { poDesigned 关掉 Inno 自己的“居中到主屏”逻辑，否则设置完又会被拉回主屏 }
  WizardForm.Position := poDesigned;
  WizardForm.Left := NewLeft;
  WizardForm.Top := NewTop;

  Log('PlaceWizard: 光标=' + IntToStr(CursorPt.X) + ',' + IntToStr(CursorPt.Y) +
      ' 显示器=(' + IntToStr(Info.rcMonitor.Left) + ',' + IntToStr(Info.rcMonitor.Top) + ')-(' +
      IntToStr(Info.rcMonitor.Right) + ',' + IntToStr(Info.rcMonitor.Bottom) + ')' +
      ' 向导=' + IntToStr(NewLeft) + ',' + IntToStr(NewTop) +
      ' 尺寸=' + IntToStr(WizardForm.Width) + 'x' + IntToStr(WizardForm.Height));
end;
procedure InitializeWizard();
var
  Title: TNewStaticText;
  Hint: TNewStaticText;
begin
  EnvPage := CreateCustomPage(wpWelcome, ExpandConstant('{cm:EnvPageTitle}'),
    ExpandConstant('{cm:EnvPageDesc}'));

  Title := TNewStaticText.Create(EnvPage);
  Title.Parent := EnvPage.Surface;
  Title.Caption := ExpandConstant('{cm:DepsTitle}');
  Title.Font.Style := [fsBold];
  Title.Top := 0;

  DotNetLabel := TNewStaticText.Create(EnvPage);
  DotNetLabel.Parent := EnvPage.Surface;
  DotNetLabel.Top := Title.Top + ScaleY(26);
  DotNetLabel.Width := EnvPage.SurfaceWidth;
  DotNetLabel.AutoSize := False;
  DotNetLabel.WordWrap := True;
  DotNetLabel.Height := ScaleY(34);

  VcLabel := TNewStaticText.Create(EnvPage);
  VcLabel.Parent := EnvPage.Surface;
  VcLabel.Top := DotNetLabel.Top + DotNetLabel.Height + ScaleY(6);
  VcLabel.Width := EnvPage.SurfaceWidth;
  VcLabel.AutoSize := False;
  VcLabel.WordWrap := True;
  VcLabel.Height := ScaleY(34);

  VlcLabel := TNewStaticText.Create(EnvPage);
  VlcLabel.Parent := EnvPage.Surface;
  VlcLabel.Top := VcLabel.Top + VcLabel.Height + ScaleY(6);
  VlcLabel.Width := EnvPage.SurfaceWidth;
  VlcLabel.AutoSize := False;
  VlcLabel.WordWrap := True;
  VlcLabel.Height := ScaleY(52);

  Hint := TNewStaticText.Create(EnvPage);
  Hint.Parent := EnvPage.Surface;
  Hint.Caption :=
    ExpandConstant('{cm:SilentHint}') + #13#10 + ExpandConstant('{cm:RebootHint}');
  Hint.Top := VlcLabel.Top + VlcLabel.Height + ScaleY(14);
  Hint.Width := EnvPage.SurfaceWidth;
  Hint.AutoSize := False;
  Hint.WordWrap := True;
  Hint.Height := ScaleY(46);
  Hint.Font.Color := clGray;

  { 向导创建完成后立刻摆位；首屏显示时再兜一次，防止 Inno 在 Show 时重新居中 }
  PlaceWizardOnCursorMonitor();
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpWelcome then
    PlaceWizardOnCursorMonitor();

  { 许可协议页默认勾选「我接受」，省掉用户手动点一下；
    NextButton 的可用性由协议页自己维护，改完单选按钮要顺手显式打开 }
  if CurPageID = wpLicense then
  begin
    WizardForm.LicenseAcceptedRadio.Checked := True;
    WizardForm.NextButton.Enabled := True;
  end;

  if CurPageID <> EnvPage.ID then
    Exit;

  if IsDotNetReady() then
  begin
    DotNetLabel.Caption := ExpandConstant('{cm:DotNetOk}');
    DotNetLabel.Font.Color := clGreen;
  end
  else
  begin
    DotNetLabel.Caption := ExpandConstant('{cm:DotNetMissing}');
    DotNetLabel.Font.Color := clRed;
  end;

  if IsVcReady() then
  begin
    VcLabel.Caption := ExpandConstant('{cm:VcOk}');
    VcLabel.Font.Color := clGreen;
  end
  else
  begin
    VcLabel.Caption := ExpandConstant('{cm:VcMissing}');
    VcLabel.Font.Color := clRed;
  end;

  if HasVlcRuntime() then
  begin
    VlcLabel.Caption := ExpandConstant('{cm:VlcOk}');
    VlcLabel.Font.Color := clGreen;
  end
  else
  begin
    VlcLabel.Caption := ExpandConstant('{cm:VlcMissing}');
    VlcLabel.Font.Color := clGray;
  end;
end;

{ ---------- 安装前静默补齐依赖 ---------- }

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
  ExePath: String;
begin
  Result := '';
  VcInstallFailed := False;

  { .NET 10 桌面运行时：缺则静默安装，失败则中止（没有它程序起不来） }
  if not IsDotNetReady() then
  begin
    WizardForm.StatusLabel.Caption := ExpandConstant('{cm:InstallingDotNet}');
    ExtractTemporaryFile('windowsdesktop-runtime-10-win-x64.exe');
    ExePath := ExpandConstant('{tmp}\windowsdesktop-runtime-10-win-x64.exe');
    if not Exec(ExePath, '/install /quiet /norestart', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    begin
      Result := ExpandConstant('{cm:DotNetExecFail}');
      Exit;
    end;

    if (ResultCode = 3010) then
      NeedsRestart := True;

    if not ((ResultCode = 0) or (ResultCode = 1638) or (ResultCode = 3010)) then
    begin
      Result := Format(ExpandConstant('{cm:DotNetInstallFail}'), [ResultCode]);
      Exit;
    end;

    #ifdef ForceMissingDeps
      PendDotNet := False;
    #endif

    if not IsDotNetReady() then
    begin
      Result := ExpandConstant('{cm:DotNetNotDetected}');
      Exit;
    end;
  end;

  { VC++ 运行库：缺则静默安装；失败不阻断（多数机器上程序仍可运行，完成页会提示） }
  if not IsVcReady() then
  begin
    WizardForm.StatusLabel.Caption := ExpandConstant('{cm:InstallingVc}');
    ExtractTemporaryFile('vc_redist.x64.exe');
    ExePath := ExpandConstant('{tmp}\vc_redist.x64.exe');
    if Exec(ExePath, '/install /quiet /norestart', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    begin
      if (ResultCode = 3010) then
        NeedsRestart := True;
      if not ((ResultCode = 0) or (ResultCode = 1638) or (ResultCode = 3010)) then
        VcInstallFailed := True;
    end
    else
      VcInstallFailed := True;

    #ifdef ForceMissingDeps
      PendVc := False;
    #endif
  end;
end;

{ ---------- 完成页补充说明 ---------- }

function UpdateReadyMemo(Space, NewLine, MemoUserInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result := MemoDirInfo;
  if MemoGroupInfo <> '' then
    Result := Result + NewLine + MemoGroupInfo;
  if MemoTasksInfo <> '' then
    Result := Result + NewLine + MemoTasksInfo;

  Result := Result + NewLine + NewLine + ExpandConstant('{cm:ReadyRuntime}') + NewLine;
  Result := Result + '  ' + ExpandConstant('{cm:ReadyDotNet}') +
    IfThenStr(IsDotNetReady(), ExpandConstant('{cm:Ready}'), ExpandConstant('{cm:ReadyAuto}')) + NewLine;
  Result := Result + '  ' + ExpandConstant('{cm:ReadyVc}') +
    IfThenStr(IsVcReady(), ExpandConstant('{cm:Ready}'), ExpandConstant('{cm:ReadyAuto}')) + NewLine;
  if HasVlcRuntime() then
    Result := Result + '  ' + ExpandConstant('{cm:ReadyVlc}') + ExpandConstant('{cm:ReadyVlcCached}')
  else
    Result := Result + '  ' + ExpandConstant('{cm:ReadyVlc}') + ExpandConstant('{cm:ReadyVlcDownload}');

  // 任务栏图标：Win10/11 不允许安装程序自动 pin（系统直接砍掉了 taskbarpin 动词），
  // 只能在完成页把话说清楚，剩下的交给用户右键一次。
  Result := Result + NewLine + NewLine + ExpandConstant('{cm:TaskbarHint}');
end;

{ ---------- 卸载：询问是否删除本地数据 ---------- }

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Exts: TArrayOfString;
  I: Integer;
  ExtKey, DefaultProg: String;
begin
  // 卸载时先清掉本程序写在 HKCU 的文件关联，否则"打开方式"里会一直挂着已删除的程序，
  // 双击媒体文件还会弹"找不到应用"
  if CurUninstallStep = usUninstall then
  begin
    // 逐个清掉本程序在扩展名下写的「打开方式」候选值，以及被我们接管的默认值。
    // 注意：这份清单必须与 FileAssociationService.VideoExtensions + AudioExtensions 保持一致，
    // 新增格式时两处都要改（安装脚本里没法直接引用 C# 常量）。
    Exts := ['mp4', 'm4v', 'mkv', 'avi', 'mov', 'qt', 'flv', 'f4v', 'ts', 'm2ts', 'mts',
             'webm', 'wmv', 'asf', 'mpg', 'mpeg', 'mpe', 'm1v', 'm2v', 'mp2v', 'vob',
             'rmvb', 'rm', '3gp', '3g2', 'ogv', 'divx', 'mxf', 'wtv', 'dvr-ms', 'amv',
             'mp3', 'flac', 'aac', 'wav', 'm4a', 'opus', 'ogg', 'wma', 'ape', 'm3u', 'm3u8'];
    for I := 0 to GetArrayLength(Exts) - 1 do
    begin
      ExtKey := 'Software\Classes\.' + Exts[I];
      RegDeleteValue(HKCU, ExtKey + '\OpenWithProgids', 'FlyFireDLANPlayer.Media');
      if RegQueryStringValue(HKCU, ExtKey, '', DefaultProg) and
         (CompareText(DefaultProg, 'FlyFireDLANPlayer.Media') = 0) then
        RegDeleteValue(HKCU, ExtKey, '');
      // Win10/11 真正生效的是 UserChoice（带哈希，程序写不了但能删）。如果它还指着本程序，
      // 卸载后双击媒体文件会弹"选择打开方式"，所以这里尝试删掉，失败也无所谓。
      if RegQueryStringValue(HKCU,
           'Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.' + Exts[I] + '\UserChoice',
           'ProgId', DefaultProg) and
         (CompareText(DefaultProg, 'FlyFireDLANPlayer.Media') = 0) then
        RegDeleteKeyIncludingSubkeys(HKCU,
          'Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.' + Exts[I] + '\UserChoice');
    end;
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\FlyFireDLANPlayer.Media');
    RegDeleteValue(HKCU, 'Software\RegisteredApplications', 'FlyFire DLAN Player');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\FlyFireDLANPlayer');
    Log('已清理文件关联：ProgId + ' + IntToStr(GetArrayLength(Exts)) + ' 个扩展名');
  end;

  if CurUninstallStep = usPostUninstall then
  begin
    if MsgBox('是否同时删除本程序的本地数据？' + #13#10 + #13#10 +
              '包括：libVLC 运行时（约 245 MB）、播放缓存、播放历史与设置。' + #13#10 +
              '选择「否」将保留，重装后可直接沿用。',
              mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{localappdata}\FlyFire DLAN Player'), True, True, True);
  end;
end;
