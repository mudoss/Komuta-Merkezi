; Komuta Merkezi - Inno Setup betigi. build.bat tarafindan /DAppVersion /DSourceDir /DOutDir ile cagrilir.
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #error SourceDir tanimli degil (build.bat uzerinden derleyin)
#endif
#ifndef OutDir
  #define OutDir "."
#endif

[Setup]
AppId={{B1D5A0C2-6D1E-4C0B-9A57-0F3C2E8A7D41}
AppName=Komuta Merkezi
AppVersion={#AppVersion}
AppVerName=Komuta Merkezi {#AppVersion}
AppPublisher=mudoss
VersionInfoCompany=mudoss
VersionInfoProductName=Komuta Merkezi
; Listede ad surumsuz gorunur; surum ayri sutunda yazar.
UninstallDisplayName=Komuta Merkezi
#ifdef Sign
SignTool=mudoss
SignedUninstaller=yes
#endif
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\Komuta Merkezi
DefaultGroupName=Komuta Merkezi
UninstallDisplayIcon={app}\KomutaMerkezi.exe
SetupIconFile=..\src\app\app.ico
OutputDir={#OutDir}
OutputBaseFilename=KomutaMerkezi-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Koyu tema (Inno Setup 6.6+): kurulum, kaldirma ve uyari pencereleri uygulamanin koyu temasiyla ayni görünür.
WizardStyle=modern dark includetitlebar
WizardBackColor=#0F1115
WizardImageFile=wizard-side.png
WizardImageBackColor=#171A21
WizardSmallImageFile=wizard-logo.png
WizardSmallImageBackColor=#0F1115
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"

[CustomMessages]
en.InstallingDriver=Installing the sensor driver...
tr.InstallingDriver=Sensor surucusu kuruluyor...
en.DriverFailed=The PawnIO sensor driver could not be installed (code %1). CPU temperature and power may not be shown.
tr.DriverFailed=PawnIO sensor surucusu kurulamadi (kod %1). CPU sicakligi ve gucu gorunmeyebilir.
en.DeleteSettings=Also delete your Komuta Merkezi settings, OSD layouts, profiles and recovery data?%n%nGPU hardware settings are not changed by this.
tr.DeleteSettings=Komuta Merkezi ayarlari, OSD duzenleri, profiller ve kurtarma verileri de silinsin mi?%n%nBu islem GPU donanim ayarlarini degistirmez.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "..\src\app\Driver\PawnIO_setup.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall; AfterInstall: InstallPawnIo

[Icons]
Name: "{group}\Komuta Merkezi"; Filename: "{app}\KomutaMerkezi.exe"
Name: "{group}\{cm:UninstallProgram,Komuta Merkezi}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Komuta Merkezi"; Filename: "{app}\KomutaMerkezi.exe"; Tasks: desktopicon

[InstallDelete]
Type: files; Name: "{app}\GpuKontrol.exe"
Type: files; Name: "{group}\GPU Kontrol.lnk"
Type: files; Name: "{autodesktop}\GPU Kontrol.lnk"

[Run]
Filename: "{app}\KomutaMerkezi.exe"; Description: "{cm:LaunchProgram,Komuta Merkezi}"; Flags: nowait postinstall skipifsilent runascurrentuser

[UninstallRun]
; Uygulamanin olusturdugu gorevleri kaldir (kurtarma bekcisi ve Windows ile baslatma).
Filename: "schtasks.exe"; Parameters: "/Delete /F /TN ""GpuKontrol\Watchdog"""; Flags: runhidden; RunOnceId: "DelWatchdogTask"
Filename: "schtasks.exe"; Parameters: "/Delete /F /TN ""GpuKontrol\Startup"""; Flags: runhidden; RunOnceId: "DelStartupTask"

[Code]
const
  PawnIoKey = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO';
  OwnKey = 'SOFTWARE\KomutaMerkezi';

var
  PawnIoNeedsRestart: Boolean;

function PawnIoInstalled: Boolean;
begin
  Result := RegKeyExists(HKLM64, PawnIoKey) or RegKeyExists(HKLM32, PawnIoKey);
end;

// SystemComponent=1: "Program ekle veya kaldir" listesinde gorunmez, surucu calismaya devam eder.
procedure HidePawnIo;
begin
  if RegKeyExists(HKLM64, PawnIoKey) then
    RegWriteDWordValue(HKLM64, PawnIoKey, 'SystemComponent', 1);
  if RegKeyExists(HKLM32, PawnIoKey) then
    RegWriteDWordValue(HKLM32, PawnIoKey, 'SystemComponent', 1);
end;

procedure InstallPawnIo;
var
  Code: Integer;
  Started: Boolean;
begin
  // Kurucu, var olan bir kurulumun ustune yazmayi reddeder.
  if not PawnIoInstalled then
  begin
    WizardForm.StatusLabel.Caption := CustomMessage('InstallingDriver');
    Started := Exec(ExpandConstant('{tmp}\PawnIO_setup.exe'), '-install -silent', '', SW_HIDE, ewWaitUntilTerminated, Code);
    Log(Format('PawnIO kurulumu cikis kodu %d', [Code]));
    if Started and ((Code = 0) or (Code = 3010)) then
    begin
      PawnIoNeedsRestart := Code = 3010;
      // Kaldirirken yalnizca bizim kurdugumuz surucu silinsin diye isaret birakilir.
      RegWriteDWordValue(HKLM64, OwnKey, 'PawnIoInstalled', 1);
    end
    else
      SuppressibleMsgBox(FmtMessage(CustomMessage('DriverFailed'), [IntToStr(Code)]), mbError, MB_OK, IDOK);
  end;
  HidePawnIo;
end;

function NeedRestart: Boolean;
begin
  Result := PawnIoNeedsRestart;
end;

// Listede gorunmedigi icin, bizim kurdugumuz PawnIO program kaldirilirken sessizce kaldirilir.
procedure RemovePawnIo;
var
  Marker: Cardinal;
  Cmd: String;
  Code: Integer;
begin
  if not RegQueryDWordValue(HKLM64, OwnKey, 'PawnIoInstalled', Marker) then exit;
  if not RegQueryStringValue(HKLM64, PawnIoKey, 'QuietUninstallString', Cmd) then
    if not RegQueryStringValue(HKLM32, PawnIoKey, 'QuietUninstallString', Cmd) then Cmd := '';
  if Cmd <> '' then
    Exec(ExpandConstant('{cmd}'), '/S /C "' + Cmd + '"', '', SW_HIDE, ewWaitUntilTerminated, Code);
  RegDeleteKeyIncludingSubkeys(HKLM64, OwnKey);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    RemovePawnIo;
    // Vulkan katman kayitlarini kaldir
    RegDeleteValue(HKCU, 'Software\Khronos\Vulkan\ImplicitLayers', ExpandConstant('{app}\Hook\GpuKontrolVk64.json'));
    RegDeleteValue(HKCU, 'Software\Khronos\Vulkan\ImplicitLayers', ExpandConstant('{app}\Hook\GpuKontrolVk32.json'));
    RegDeleteValue(HKLM64, 'Software\Khronos\Vulkan\ImplicitLayers', ExpandConstant('{app}\Hook\GpuKontrolVk64.json'));
    RegDeleteValue(HKLM32, 'Software\Khronos\Vulkan\ImplicitLayers', ExpandConstant('{app}\Hook\GpuKontrolVk32.json'));
  end;
  if CurUninstallStep = usPostUninstall then
  begin
    // Ayarlar varsayilan olarak korunur; sessiz kaldirmada hic silinmez.
    if not UninstallSilent then
      if MsgBox(CustomMessage('DeleteSettings'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(ExpandConstant('{userappdata}\GpuKontrol'), True, True, True);
        DelTree(ExpandConstant('{commonappdata}\GpuKontrol'), True, True, True);
      end;
  end;
end;
