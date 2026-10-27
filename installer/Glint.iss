; Glint yükleyicisi (Inno Setup 6). Doğrudan derlemek yerine build-installer.ps1'i çalıştır:
; uygulamayı yayımlar, sürümü Glint.csproj'dan alır ve bin\installer\Glint-Setup-<sürüm>.exe üretir.

#define AppName "Glint"
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #error SourceDir tanımlı değil: build-installer.ps1 ile derle
#endif

[Setup]
; AppId kalıcıdır: güncellemeler aynı kurulumun üzerine yazılsın diye değiştirilmez
AppId={{FCD53071-A376-41DE-9DFE-1E110FC0AB68}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Law0ff
AppPublisherURL=https://github.com/Law0ff/Glint
AppSupportURL=https://github.com/Law0ff/Glint/issues
; Yönetici izni gerekmez; uygulama bu sabit klasörden çalıştığını bilir (AppInfo.InstallFolder)
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
SetupIconFile=..\Assets\Glint.ico
UninstallDisplayIcon={app}\Glint.exe
UninstallDisplayName={#AppName}
WizardStyle=modern
; Dil sorulmaz: Windows Türkçe ise Türkçe, değilse İngilizce açılır
ShowLanguageDialog=auto
Compression=lzma2/ultra64
SolidCompression=yes
; Çalışan Glint'i kendimiz kapatıyoruz (aşağıdaki [Code])
CloseApplications=no

[Languages]
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
tr.StartupTask=Windows açılınca Glint'i başlat
en.StartupTask=Start Glint when Windows starts

[Tasks]
Name: "startup"; Description: "{cm:StartupTask}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; Önceki sürümden kalan dosyalar yenileriyle karışmasın (klasör sadece Glint'e ait)
Type: filesandordirs; Name: "{app}\*"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\Glint.exe"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\Glint.exe"; Tasks: desktopicon

[Registry]
; Değer adı uygulamanın ayarlarındaki "Windows ile başlat" ile aynı (StartupService)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Glint"; \
  ValueData: """{app}\Glint.exe"""; Tasks: startup; Flags: uninsdeletevalue

[Run]
Filename: "{app}\Glint.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; Sessiz kurulumda (güncelleme) de yeniden başlasın
Filename: "{app}\Glint.exe"; Flags: nowait; Check: WizardSilent

[UninstallRun]
; Başlangıç kaydını ve Claude Code hook'unu temizle (sadece bu kopyayı gösteriyorlarsa)
Filename: "{app}\Glint.exe"; Parameters: "--uninstall"; Flags: runhidden waituntilterminated; RunOnceId: "GlintCleanup"

[Code]
procedure CloseGlint;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM Glint.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(400);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CloseGlint;
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  CloseGlint;
  Result := True;
end;
