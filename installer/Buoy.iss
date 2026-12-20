; 小浮标 Windows 安装包
; 自包含版：build\publish.ps1
; 框架依赖版：build\publish.ps1 -FrameworkDependent（目标机需 .NET 10 桌面运行时）
; 编译：ISCC.exe /DAppVersion=0.9.2 installer\Buoy.iss

#ifndef AppVersion
  #define AppVersion "0.9.2"
#endif

#ifndef PublishDir
  #define PublishDir "..\artifacts\publish\win-x64"
#endif

#ifndef OutputSuffix
  #define OutputSuffix ""
#endif

#define AppName "小浮标"
#define AppExeName "Buoy.exe"
#define AppPublisher "Buoy"
#define AppId "{{5A99EF6A-8D0F-428F-9B64-47564C828943}"

[Setup]
AppId={#AppId}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL=mailto:458225467@qq.com
AppSupportURL=mailto:458225467@qq.com
VersionInfoVersion={#AppVersion}
VersionInfoCompany={#AppPublisher}
VersionInfoDescription={#AppName} 安装程序
VersionInfoProductName={#AppName}
DefaultDirName={localappdata}\Programs\Buoy
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.14393
OutputDir=..\artifacts\installer
OutputBaseFilename=Buoy-{#AppVersion}-win-x64{#OutputSuffix}-setup
SetupIconFile=..\src\Buoy.App\Assets\Buoy.ico
WizardSmallImageFile=..\src\Buoy.App\Assets\Buoy-64.png
UninstallDisplayIcon={app}\{#AppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
DisableDirPage=auto
ChangesAssociations=no
ShowLanguageDialog=no
Uninstallable=yes
UsePreviousAppDir=yes

[Languages]
Name: "chinesesimplified"; MessagesFile: "Languages\ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："; Flags: unchecked
Name: "autostart"; Description: "开机时自动启动{#AppName}"; GroupDescription: "附加任务："; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Comment: "桌面边条式工作进度与泳道看板"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Comment: "桌面边条式工作进度与泳道看板"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Buoy"; ValueData: """{app}\{#AppExeName}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#AppExeName}"; Description: "立即运行{#AppName}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\{#AppExeName}"; Check: ShouldRelaunch; Flags: nowait

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunValueName = 'Buoy';

{ 应用内更新以 /RELAUNCH=1 静默调起安装器；装完自动回到运行状态。 }
function ShouldRelaunch(): Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;

#ifdef FrameworkDependent
{ 框架依赖版需要 .NET 10 桌面运行时。.NET 安装器是 32 位程序，
  版本信息可能写入 64 位视图，也可能写入 WOW6432Node，两个视图都要查。 }
function RegistryHasDesktopRuntime10(RootKey: Integer; const SubKey: String): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetValueNames(RootKey, SubKey, Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if Pos('10.', Names[I]) = 1 then
      begin
        Result := True;
        Exit;
      end;
end;

function HasDotNetDesktopRuntime10: Boolean;
begin
  Result :=
    RegistryHasDesktopRuntime10(HKEY_LOCAL_MACHINE,
      'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App') or
    RegistryHasDesktopRuntime10(HKEY_LOCAL_MACHINE,
      'SOFTWARE\WOW6432Node\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App') or
    RegistryHasDesktopRuntime10(HKEY_CURRENT_USER,
      'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App') or
    RegistryHasDesktopRuntime10(HKEY_CURRENT_USER,
      'SOFTWARE\WOW6432Node\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App');
end;

function InitializeSetup: Boolean;
var
  ErrorCode: Integer;
begin
  Result := True;
  if not HasDotNetDesktopRuntime10 then
  begin
    if MsgBox('小浮标需要 .NET 10 桌面运行时（x64），当前电脑未检测到。' + #13#10 + #13#10 +
              '是否打开下载页面？安装运行时后请重新运行本安装程序。',
              mbConfirmation, MB_YESNO) = IDYES then
      ShellExec('open', 'https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0',
        '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
    Result := False;
  end;
end;
#endif

procedure CurStepChanged(CurStep: TSetupStep);
var
  Existing: String;
begin
  { 升级或从绿色版迁移时，把已有的开机自启项指向新安装位置 }
  if CurStep = ssPostInstall then
  begin
    if RegQueryStringValue(HKEY_CURRENT_USER, RunKey, RunValueName, Existing) then
      RegWriteStringValue(HKEY_CURRENT_USER, RunKey, RunValueName,
        '"' + ExpandConstant('{app}\{#AppExeName}') + '"');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  { 卸载只清理程序与自启项，保留 %APPDATA%\Buoy 中的用户数据 }
  if CurUninstallStep = usPostUninstall then
    RegDeleteValue(HKEY_CURRENT_USER, RunKey, RunValueName);
end;