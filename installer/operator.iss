; WarnetOperatorSetup.exe: the cashier PC (server + operator app). Built by tools\installer\build-installer.ps1.
; Run it ONLY on the cashier PC or inside Windows Sandbox / a VM, never on the developer laptop.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish\operator"
#endif
#define AppName "Billing Warnet C3NeT"
#define AppExe "Warnet.Operator.exe"
#define AgentAppId "{{8B0D2C4E-6A1F-4F7B-9C35-2E9A7D1B5F40}"
#define FirewallRule "Warnet Server (TCP 5000)"

[Setup]
AppId={{6F1C2E7A-0B5D-4C2E-9A61-3D7B4E2A8C11}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=C3NeT
DefaultDirName={autopf}\Warnet
DisableDirPage=yes
DisableProgramGroupPage=yes
OutputBaseFilename=WarnetOperatorSetup
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
WizardStyle=modern
CloseApplications=no
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExe}
SetupLogging=yes

[Languages]
Name: "id"; MessagesFile: "compiler:Default.isl,Indonesian.isl"

[Tasks]
Name: "autostart"; Description: "Buka aplikasi kasir otomatis saat Windows dinyalakan (disarankan)"
Name: "desktopicon"; Description: "Buat ikon di desktop"

[Dirs]
; Database, photos, banner, logs, backups: the normal Windows user running the app must be able to write here.
; Never removed by the uninstaller (deleting needs a separate question, default No).
Name: "{commonappdata}\Warnet"; Permissions: users-modify; Flags: uninsneveruninstall

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon
Name: "{commonstartup}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: autostart

[Run]
; Customer PCs connect on TCP 5000: allowed for PRIVATE networks only.
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""{#FirewallRule}"""; Flags: runhidden
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""{#FirewallRule}"" dir=in action=allow protocol=TCP localport=5000 profile=private"; Flags: runhidden; StatusMsg: "Membuka port 5000 untuk PC pelanggan (jaringan Pribadi saja)..."
Filename: "{app}\{#AppExe}"; Description: "Buka sekarang"; Flags: postinstall nowait skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""{#FirewallRule}"""; Flags: runhidden; RunOnceId: "firewall"

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6F1C2E7A-0B5D-4C2E-9A61-3D7B4E2A8C11}_is1';
  AgentUninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8B0D2C4E-6A1F-4F7B-9C35-2E9A7D1B5F40}_is1';

var
  LanText: String;

function AppRunning(): Boolean;
var Code: Integer;
begin
  Result := Exec(ExpandConstant('{cmd}'), '/C tasklist /FI "IMAGENAME eq {#AppExe}" /NH | find /I "{#AppExe}"', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

// Upgrade / uninstall: warn, ask the running app to close cleanly (--quit), force only if it does not close.
procedure CloseRunningApp(Exe: String);
var Code, I: Integer;
begin
  if not AppRunning() then Exit;
  if not (WizardSilent() or UninstallSilent()) then
    MsgBox('Aplikasi kasir sedang berjalan dan akan ditutup sekarang.' + #13#10 + #13#10 +
      'PC pelanggan yang sedang dipakai tetap jalan; waktunya berhenti sebentar sampai aplikasi kasir dibuka lagi.', mbInformation, MB_OK);
  if FileExists(Exe) then Exec(Exe, '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
  for I := 1 to 40 do
  begin
    if not AppRunning() then Exit;
    Sleep(500);
  end;
  Exec(ExpandConstant('{cmd}'), '/C taskkill /IM {#AppExe} /F', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(1000);
end;

function InitializeSetup(): Boolean;
var Installed: String; NewV, OldV: Int64;
begin
  Result := True;
  if RegKeyExists(HKLM64, AgentUninstallKey) then
  begin
    SuppressibleMsgBox('Komputer ini sudah dipasang sebagai PC PELANGGAN (Warnet Agent).' + #13#10 +
      'Aplikasi kasir tidak boleh dipasang di PC pelanggan. Pasang di komputer kasir.', mbCriticalError, MB_OK, IDOK);
    Result := False;
    Exit;
  end;
  // Refuse a downgrade (an older setup over a newer installation).
  if RegQueryStringValue(HKLM64, UninstallKey, 'DisplayVersion', Installed) then
    if StrToVersion(Installed, OldV) and StrToVersion('{#AppVersion}', NewV) and (ComparePackedVersion(NewV, OldV) < 0) then
    begin
      SuppressibleMsgBox('Versi yang terpasang (' + Installed + ') lebih baru dari setup ini ({#AppVersion}).' + #13#10 +
        'Pakai setup versi ' + Installed + ' atau yang lebih baru.', mbCriticalError, MB_OK, IDOK);
      Result := False;
    end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  CloseRunningApp(ExpandConstant('{app}\{#AppExe}'));
end;

procedure CurStepChanged(CurStep: TSetupStep);
var Code: Integer;
begin
  if CurStep <> ssPostInstall then Exit;
  // Public network: Windows blocks the customer PCs. Explain, never change it silently.
  if Exec('powershell.exe', '-NoProfile -ExecutionPolicy Bypass -Command "if (Get-NetConnectionProfile | Where-Object NetworkCategory -eq ''Public'') { exit 1 }"',
      '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 1) then
  begin
    Log('Jaringan Publik terdeteksi: pesan ditampilkan, tidak diubah.');
    SuppressibleMsgBox('Jaringan komputer ini disetel "Publik". PC pelanggan TIDAK bisa tersambung selama begitu.' + #13#10 + #13#10 +
      'Cara mengubah (sekali saja):' + #13#10 +
      '1. Buka Settings > Network & internet.' + #13#10 +
      '2. Klik Ethernet (atau Wi-Fi) yang dipakai.' + #13#10 +
      '3. Pilih "Private network" / "Pribadi".' + #13#10 + #13#10 +
      'Setup tidak mengubahnya sendiri.', mbInformation, MB_OK, IDOK);
  end;
end;

// Last page: this PC's LAN address, typed in every customer-PC setup.
procedure CurPageChanged(CurPageID: Integer);
var Code: Integer; Lines: TArrayOfString; F: String;
begin
  if CurPageID <> wpFinished then Exit;
  F := ExpandConstant('{tmp}\lan-ip.txt');
  if (LanText = '') and Exec(ExpandConstant('{app}\{#AppExe}'), '--lan-ip-to "' + F + '"', '', SW_HIDE, ewWaitUntilTerminated, Code)
     and LoadStringsFromFile(F, Lines) and (GetArrayLength(Lines) > 0) then
    LanText := Lines[0];
  if LanText = '' then LanText := '(tidak ada jaringan LAN yang tersambung)';
  WizardForm.FinishedLabel.Caption := 'Aplikasi kasir sudah terpasang.' + #13#10 + #13#10 +
    'ALAMAT KOMPUTER KASIR:  ' + LanText + #13#10 + #13#10 +
    'Catat alamat ini. Ketik alamat ini saat memasang WarnetAgentSetup di setiap PC pelanggan.' + #13#10 +
    'Alamat ini harus TETAP: minta yang mengatur router memberi IP tetap (DHCP reservation) untuk komputer ini. Setup tidak mengubah pengaturan jaringan.' + #13#10 + #13#10 +
    'Saat pertama dibuka, aplikasi menampilkan setup awal (operator, PIN owner, dan lainnya).';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then CloseRunningApp(ExpandConstant('{app}\{#AppExe}'));
  if CurUninstallStep = usPostUninstall then
  begin
    // Data stays unless the person clearly says so (default No; a silent uninstall always keeps it).
    if (not UninstallSilent()) and DirExists(ExpandConstant('{commonappdata}\Warnet')) and
       (MsgBox('Hapus juga SEMUA DATA warnet (database, laporan, foto, backup di C:\ProgramData\Warnet)?' + #13#10 + #13#10 +
        'Pilih Tidak kalau ragu. Data yang dihapus tidak bisa kembali.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
      DelTree(ExpandConstant('{commonappdata}\Warnet'), True, True, True);
  end;
end;
