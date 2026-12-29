; WarnetAgentSetup.exe: a customer PC (lock screen, Windows service, Pelanggan account, auto-login, lock-down).
; Run it ONLY on a customer PC or inside Windows Sandbox / a VM, never on the developer laptop or the cashier PC.
; Silent (many PCs):  WarnetAgentSetup.exe /VERYSILENT /SERVER=192.168.1.10 /PCPELANGGAN=ya   (refused without /PCPELANGGAN=ya)

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish\agent"
#endif
#define AppName "Warnet Agent (PC pelanggan)"
#define ServiceExe "Warnet.Agent.Service.exe"

[Setup]
AppId={{8B0D2C4E-6A1F-4F7B-9C35-2E9A7D1B5F40}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=C3NeT
DefaultDirName={autopf}\Warnet Agent
DisableDirPage=yes
DisableProgramGroupPage=yes
OutputBaseFilename=WarnetAgentSetup
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
WizardStyle=modern
CloseApplications=no
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\ui\Warnet.Agent.UI.exe
SetupLogging=yes

[Languages]
Name: "id"; MessagesFile: "compiler:Default.isl,Indonesian.isl"

[Files]
; Extracted first (to check the admin accounts before anything is changed).
Source: "{#PublishDir}\service\{#ServiceExe}"; Flags: dontcopy
Source: "{#PublishDir}\service\*"; DestDir: "{app}\service"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PublishDir}\ui\*"; DestDir: "{app}\ui"; Flags: ignoreversion recursesubdirs createallsubdirs

[Code]
const
  OperatorUninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6F1C2E7A-0B5D-4C2E-9A61-3D7B4E2A8C11}_is1';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{8B0D2C4E-6A1F-4F7B-9C35-2E9A7D1B5F40}_is1';

var
  ConfirmPage: TInputOptionWizardPage;
  ServerPage: TInputQueryWizardPage;
  ApplyOk: Boolean;

// ---------- the server address ----------

function IsByte(S: String): Boolean;
var N, I: Integer;
begin
  Result := (Length(S) >= 1) and (Length(S) <= 3) and not ((Length(S) > 1) and (S[1] = '0'));
  if not Result then Exit;
  for I := 1 to Length(S) do if (S[I] < '0') or (S[I] > '9') then begin Result := False; Exit; end;
  N := StrToInt(S);
  Result := N <= 255;
end;

// Same rule as AgentInstallRules.ServerIpError (tested in C#): IPv4 like 192.168.1.10.
function IpError(Ip: String): String;
var Parts: TArrayOfString; Rest: String; I, P, First: Integer;
begin
  Result := 'Tulis alamat IP komputer kasir, contoh 192.168.1.10.';
  Ip := Trim(Ip); Rest := Ip;
  SetArrayLength(Parts, 0);
  repeat
    P := Pos('.', Rest);
    SetArrayLength(Parts, GetArrayLength(Parts) + 1);
    if P > 0 then begin Parts[GetArrayLength(Parts) - 1] := Copy(Rest, 1, P - 1); Rest := Copy(Rest, P + 1, Length(Rest)); end
    else begin Parts[GetArrayLength(Parts) - 1] := Rest; Rest := ''; end;
  until P = 0;
  if GetArrayLength(Parts) <> 4 then Exit;
  for I := 0 to 3 do if not IsByte(Parts[I]) then Exit;
  First := StrToInt(Parts[0]);
  if (First = 0) or (First = 127) or (First >= 224) then
  begin
    Result := 'Alamat ini tidak bisa dipakai. Lihat alamat di halaman terakhir setup kasir.';
    Exit;
  end;
  Result := '';
end;

function ServerIp(): String;
begin
  if WizardSilent() then Result := Trim(ExpandConstant('{param:SERVER|}')) else Result := Trim(ServerPage.Values[0]);
end;

function TestServer(Ip: String): Boolean;
var Code: Integer;
begin
  Result := Exec('powershell.exe', '-NoProfile -ExecutionPolicy Bypass -Command "try { $null = Invoke-RestMethod -TimeoutSec 4 ''http://' + Ip +
    ':5000/api/pairing/status?code=000000''; exit 0 } catch { exit 1 }"', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

procedure TestButtonClick(Sender: TObject);
var E: String;
begin
  E := IpError(ServerPage.Values[0]);
  if E <> '' then begin MsgBox(E, mbError, MB_OK); Exit; end;
  if TestServer(Trim(ServerPage.Values[0])) then
    MsgBox('Tersambung ke komputer kasir di ' + Trim(ServerPage.Values[0]) + '.', mbInformation, MB_OK)
  else
    MsgBox('Belum bisa tersambung ke ' + Trim(ServerPage.Values[0]) + ':5000.' + #13#10 + #13#10 +
      'Cek: aplikasi kasir sudah dibuka? Alamatnya benar? Kabel LAN tersambung? Jaringan komputer kasir "Pribadi" (bukan Publik)?' + #13#10 +
      'Boleh lanjut dulu; PC akan terus mencoba tersambung.', mbError, MB_OK);
end;

// ---------- pages ----------

procedure InitializeWizard();
var B: TNewButton;
begin
  ConfirmPage := CreateInputOptionPage(wpWelcome, 'Ini PC pelanggan?', 'Baca dulu apa yang akan berubah di komputer ini.',
    'Setup ini menjadikan komputer ini PC PELANGGAN warnet:' + #13#10 +
    '- dibuat akun Windows "Pelanggan" dan Windows masuk otomatis ke akun itu;' + #13#10 +
    '- di akun Pelanggan: Task Manager, Control Panel/Settings, Registry, Command Prompt dan menu Ctrl+Alt+Del dibatasi;' + #13#10 +
    '- layar kunci C3NeT selalu tampil dan hanya kasir yang membuka PC;' + #13#10 +
    '- kasir bisa restart dan mematikan PC ini dari jauh.' + #13#10 +
    'Akun admin lain tidak diubah. Semua bisa dikembalikan dengan menghapus aplikasi ini.',
    False, False);
  ConfirmPage.Add('Ya, ini PC PELANGGAN (bukan komputer kasir, bukan komputer pribadi).');

  ServerPage := CreateInputQueryPage(ConfirmPage.ID, 'Alamat komputer kasir', 'PC ini tersambung ke komputer kasir lewat LAN.',
    'Ketik alamat yang tampil di halaman terakhir setup kasir (contoh 192.168.1.10).');
  ServerPage.Add('Alamat IP komputer kasir:', False);
  ServerPage.Values[0] := GetPreviousData('ServerIP', '');
  B := TNewButton.Create(ServerPage);
  B.Parent := ServerPage.Surface;
  B.Caption := 'Tes sambungan';
  B.Width := ScaleX(120);
  B.Height := ScaleY(26);
  B.Top := ServerPage.Edits[0].Top + ServerPage.Edits[0].Height + ScaleY(12);
  B.Left := ServerPage.Edits[0].Left;
  B.OnClick := @TestButtonClick;
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'ServerIP', ServerIp());
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var E: String;
begin
  Result := True;
  if WizardSilent() then Exit;   // silent: /PCPELANGGAN=ya and /SERVER were checked in InitializeSetup (no dialogs)
  if CurPageID = ConfirmPage.ID then
  begin
    Result := ConfirmPage.Values[0];
    if not Result then MsgBox('Centang dulu "Ya, ini PC PELANGGAN" kalau komputer ini memang PC pelanggan. Kalau bukan, klik Batal.', mbError, MB_OK);
  end
  else if CurPageID = ServerPage.ID then
  begin
    E := IpError(ServerPage.Values[0]);
    if E <> '' then begin MsgBox(E, mbError, MB_OK); Result := False; Exit; end;
    if not TestServer(Trim(ServerPage.Values[0])) then
      Result := MsgBox('Belum bisa tersambung ke komputer kasir di ' + Trim(ServerPage.Values[0]) + '.' + #13#10 + #13#10 +
        'Lanjut saja? (PC akan terus mencoba tersambung setelah dipasang.)', mbConfirmation, MB_YESNO) = IDYES;
  end;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  if RegKeyExists(HKLM64, OperatorUninstallKey) then
  begin
    SuppressibleMsgBox('Aplikasi KASIR (Billing Warnet C3NeT) terpasang di komputer ini.' + #13#10 +
      'Setup PC pelanggan tidak boleh dipasang di komputer kasir.', mbCriticalError, MB_OK, IDOK);
    Result := False;
    Exit;
  end;
  if WizardSilent() then
  begin
    if CompareText(ExpandConstant('{param:PCPELANGGAN|}'), 'ya') <> 0 then
    begin
      Log('Ditolak: mode diam tanpa /PCPELANGGAN=ya.');
      Result := False;
      Exit;
    end;
    if IpError(ServerIp()) <> '' then
    begin
      Log('Ditolak: /SERVER tidak valid: ' + ServerIp());
      Result := False;
    end;
  end;
end;

// Before any change: stop the old service (upgrade) and check that an admin account stays usable.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var Code: Integer; Txt: AnsiString;
begin
  Result := '';
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop WarnetAgent', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(2000);
  Exec(ExpandConstant('{cmd}'), '/C taskkill /IM Warnet.Agent.UI.exe /F', '', SW_HIDE, ewWaitUntilTerminated, Code);
  ExtractTemporaryFile('{#ServiceExe}');
  Exec(ExpandConstant('{cmd}'), '/C ""' + ExpandConstant('{tmp}\{#ServiceExe}') + '" setup check-admins > "' + ExpandConstant('{tmp}\admins.txt') + '" 2>&1"',
    '', SW_HIDE, ewWaitUntilTerminated, Code);
  LoadStringFromFile(ExpandConstant('{tmp}\admins.txt'), Txt);
  Log('check-admins: ' + IntToStr(Code) + ' ' + String(Txt));
  if Code = 3 then
    Result := 'Tidak ada akun administrator lain yang aktif di PC ini.' + #13#10 +
      'Kalau dilanjutkan, pemilik tidak bisa masuk untuk perawatan. Buat dulu satu akun admin dengan password, lalu jalankan setup lagi.' + #13#10 + #13#10 + 'Tidak ada yang diubah.'
  else if Code = 2 then
  begin
    if SuppressibleMsgBox(String(Txt) + #13#10 + 'Tetap lanjut?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDYES) <> IDYES then
      Result := 'Dibatalkan. Beri password ke akun admin dulu, lalu jalankan setup lagi. Tidak ada yang diubah.';
  end
  else if Code <> 0 then
    Result := 'Pemeriksaan akun admin gagal (' + IntToStr(Code) + '). Tidak ada yang diubah.' + #13#10 + String(Txt);
end;

// After the files: Pelanggan account, lock-down, auto-login, service, marker. Rolled back by itself on failure.
procedure CurStepChanged(CurStep: TSetupStep);
var Code: Integer; ApplyTxt: AnsiString;
begin
  if CurStep <> ssPostInstall then Exit;
  Exec(ExpandConstant('{cmd}'), '/C ""' + ExpandConstant('{app}\service\{#ServiceExe}') + '" setup apply --server ' + ServerIp() +
    ' > "' + ExpandConstant('{tmp}\apply.txt') + '" 2>&1"', '', SW_HIDE, ewWaitUntilTerminated, Code);
  ApplyOk := Code = 0;
  if LoadStringFromFile(ExpandConstant('{tmp}\apply.txt'), ApplyTxt) then Log('apply output: ' + String(ApplyTxt));
  Log('apply: ' + IntToStr(Code));
  if not ApplyOk then
    SuppressibleMsgBox('Pengaturan PC pelanggan GAGAL dan semua perubahan Windows sudah dikembalikan.' + #13#10 +
      'Detail ada di C:\ProgramData\Warnet\logs\agent-service.log.' + #13#10 +
      'File program masih ada: hapus lewat Settings > Apps > "Warnet Agent", lalu coba lagi.', mbCriticalError, MB_OK, IDOK);
end;

// "Restart sekarang?" on the last page (only when everything was applied).
function NeedRestart(): Boolean;
begin
  Result := ApplyOk;
end;

// ---------- uninstall ----------

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var Code: Integer; Args: String;
begin
  if CurUninstallStep <> usUninstall then Exit;
  Args := 'setup undo';
  // The Pelanggan account and its files stay unless the person says so (default No; silent always keeps them).
  if (not UninstallSilent()) and (MsgBox('Hapus juga akun Windows "Pelanggan" beserta file-filenya?' + #13#10 + #13#10 +
      'Pilih Tidak kalau ragu.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
    Args := Args + ' --delete-user';
  Exec(ExpandConstant('{app}\service\{#ServiceExe}'), Args, '', SW_HIDE, ewWaitUntilTerminated, Code);
  Log('undo: ' + IntToStr(Code));
end;
