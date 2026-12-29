# Automatic test of a setup file. INSIDE WINDOWS SANDBOX ONLY (refuses on the laptop).
# Started by try-setup.ps1 -SelfTest. Result: Desktop\logs\selftest-<setup>.log (= artifacts\sandbox-setup\logs on the laptop).
param([ValidateSet('Operator', 'Agent')][string]$Setup = 'Operator', [string]$Server = '', [switch]$KeepInstalled, [switch]$Pair)

$ErrorActionPreference = 'Continue'
. "$PSScriptRoot\sandbox-guard.ps1"
Assert-InWindowsSandbox

$desk = [Environment]::GetFolderPath('Desktop')
$logs = Join-Path $desk 'logs'
$exe = Join-Path $desk "installer\Warnet$($Setup)Setup.exe"
$log = Join-Path $logs "selftest-$($Setup.ToLower()).log"
Remove-Item $log -ErrorAction SilentlyContinue
$script:fails = 0
function Say($t) { "$(Get-Date -Format HH:mm:ss) $t" | Tee-Object -FilePath $log -Append | Out-Host }
function Check($name, [bool]$ok, $detail = '') {
    if (-not $ok) { $script:fails++ }
    Say ("{0} {1}{2}" -f $(if ($ok) { 'LULUS' } else { 'GAGAL' }), $name, $(if ($detail) { " ($detail)" } else { '' }))
}
function RunSetup($file, [string[]]$a, $name) {
    $p = Start-Process $file -ArgumentList $a -PassThru
    if (-not $p.WaitForExit(240000)) {
        Say "$name MACET > 4 menit. Proses yang jalan:"
        Get-CimInstance Win32_Process | Where-Object { $_.Name -match 'Warnet|unins|is-|\.tmp|cmd|sc\.exe|powershell|taskkill|net' } |
            ForEach-Object { Say "   $($_.ProcessId) $($_.Name) :: $($_.CommandLine)" }
        Get-Process | Where-Object MainWindowTitle | ForEach-Object { Say "   jendela: $($_.ProcessName) '$($_.MainWindowTitle)'" }
        Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        return -1
    }
    Say "$name -> kode $($p.ExitCode)"
    return $p.ExitCode
}
function Reg($path, $name) { try { (Get-ItemProperty -Path $path -Name $name -ErrorAction Stop).$name } catch { $null } }

Say "Selftest $Setup ($(Split-Path $exe -Leaf), $([math]::Round((Get-Item $exe).Length / 1MB, 1)) MB)"

if ($Setup -eq 'Operator') {
    $app = 'C:\Program Files\Warnet'
    $rule = 'Warnet Server (TCP 5000)'
    $startup = Join-Path ([Environment]::GetFolderPath('CommonStartup')) 'Billing Warnet C3NeT.lnk'

    RunSetup $exe @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$logs\operator-install.log") 'Pasang' | Out-Null
    Check 'program terpasang' (Test-Path "$app\Warnet.Operator.exe")
    $fw = Get-NetFirewallRule -DisplayName $rule -ErrorAction SilentlyContinue
    Check 'firewall TCP 5000 hanya Private' ($fw -and "$($fw.Profile)" -eq 'Private') "$($fw.Profile)"
    Check 'buka otomatis saat login (Startup)' (Test-Path $startup)
    $acl = (Get-Acl 'C:\ProgramData\Warnet').Access | Where-Object { $_.IdentityReference -match 'Users$' -and $_.FileSystemRights -match 'Modify' }
    Check 'C:\ProgramData\Warnet bisa ditulis user biasa' ([bool]$acl)

    Say 'Buka aplikasi (seperti user biasa membuka shortcut)...'
    Start-Process "$app\Warnet.Operator.exe"
    $listen = $null
    for ($i = 0; $i -lt 60 -and -not $listen; $i++) { Start-Sleep 1; $listen = Get-NetTCPConnection -LocalPort 5000 -State Listen -ErrorAction SilentlyContinue }
    Check 'server mendengar di LAN 0.0.0.0:5000 tanpa env' ([bool]($listen | Where-Object LocalAddress -eq '0.0.0.0')) "$($listen.LocalAddress -join ',')"
    $api = try { (Invoke-RestMethod 'http://127.0.0.1:5000/api/pairing/status?code=000000' -TimeoutSec 5).status } catch { "error $_" }
    Check 'API pendaftaran PC menjawab' ($api -eq 'unknown') $api
    Check 'database baru di C:\ProgramData\Warnet' (Test-Path 'C:\ProgramData\Warnet\warnet.db')
    $ipFile = Join-Path $env:TEMP 'lan.txt'
    Start-Process "$app\Warnet.Operator.exe" -ArgumentList '--lan-ip-to', $ipFile -Wait
    Check 'alamat LAN untuk halaman terakhir' ((Test-Path $ipFile) -and (Get-Content $ipFile | Select-Object -First 1)) "$(Get-Content $ipFile -ErrorAction SilentlyContinue | Select-Object -First 1)"
    $dbBefore = (Get-Item 'C:\ProgramData\Warnet\warnet.db').Length

    Say 'Upgrade di atas dirinya sendiri (aplikasi sedang jalan)...'
    RunSetup $exe @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$logs\operator-upgrade.log") 'Upgrade' | Out-Null
    Check 'aplikasi ditutup untuk upgrade' (-not (Get-Process Warnet.Operator -ErrorAction SilentlyContinue))
    $crash = Test-Path 'C:\ProgramData\Warnet\logs\crash.log'
    Check 'ditutup rapi (tidak tercatat crash)' (-not $crash)
    Check 'database tetap ada setelah upgrade' ((Test-Path 'C:\ProgramData\Warnet\warnet.db') -and (Get-Item 'C:\ProgramData\Warnet\warnet.db').Length -ge $dbBefore)
    Check 'firewall masih satu aturan' (@(Get-NetFirewallRule -DisplayName $rule -ErrorAction SilentlyContinue).Count -eq 1)

    if (-not $KeepInstalled) {
        Say 'Hapus aplikasi (diam: data tetap)...'
        RunSetup "$app\unins000.exe" @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') 'Uninstall' | Out-Null
        Start-Sleep 3
        Check 'program terhapus' (-not (Test-Path "$app\Warnet.Operator.exe"))
        Check 'aturan firewall terhapus' (-not (Get-NetFirewallRule -DisplayName $rule -ErrorAction SilentlyContinue))
        Check 'Startup terhapus' (-not (Test-Path $startup))
        Check 'data tetap ada' (Test-Path 'C:\ProgramData\Warnet\warnet.db')
    }
}
else {
    if (-not $Server) { $Server = (Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Sort-Object RouteMetric | Select-Object -First 1).NextHop }
    $wl = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon'
    $pol = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'
    $names = 'AutoAdminLogon', 'DefaultUserName', 'DefaultDomainName', 'DefaultPassword', 'AutoLogonCount'
    $before = @{}; foreach ($n in $names) { $before[$n] = Reg $wl $n }; $before['HideFastUserSwitching'] = Reg $pol 'HideFastUserSwitching'
    Say ("Sebelum: " + (($before.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join '; '))

    $code = RunSetup $exe @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/SERVER=$Server", "/LOG=$logs\agent-refused.log") 'Pasang diam TANPA /PCPELANGGAN=ya'
    Check 'ditolak tanpa /PCPELANGGAN=ya' (($code -ne 0) -and -not (Get-LocalUser Pelanggan -ErrorAction SilentlyContinue) -and -not (Get-Service WarnetAgent -ErrorAction SilentlyContinue))

    RunSetup $exe @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/SERVER=$Server", '/PCPELANGGAN=ya', "/LOG=$logs\agent-install.log") "Pasang (server $Server)" | Out-Null
    Copy-Item 'C:\ProgramData\Warnet\logs\agent-service.log' (Join-Path $logs 'agent-service-install.log') -ErrorAction SilentlyContinue
    $u = Get-LocalUser Pelanggan -ErrorAction SilentlyContinue
    Check 'akun Pelanggan dibuat (user biasa)' ($u -and $u.Enabled -and -not (Get-LocalGroupMember -SID S-1-5-32-544 | Where-Object Name -like '*\Pelanggan'))
    Check 'login otomatis Pelanggan' ((Reg $wl 'AutoAdminLogon') -eq '1' -and (Reg $wl 'DefaultUserName') -eq 'Pelanggan')
    Check 'tidak ada password teks di registry' ($null -eq (Reg $wl 'DefaultPassword'))
    Check 'Switch user disembunyikan (seluruh PC)' ((Reg $pol 'HideFastUserSwitching') -eq 1)
    for ($i = 0; $i -lt 20 -and (Get-Service WarnetAgent -ErrorAction SilentlyContinue).Status -ne 'Running'; $i++) { Start-Sleep 1 }
    $svc = Get-CimInstance Win32_Service -Filter "Name='WarnetAgent'"
    Check 'service Automatic + jalan' ($svc -and $svc.StartMode -eq 'Auto' -and $svc.State -eq 'Running') "$($svc.StartMode) $($svc.State)"
    $qf = (sc.exe qfailure WarnetAgent) -join ' '
    Check 'service restart sendiri kalau gagal' ($qf -match 'RESTART')
    Check 'penanda PC pelanggan ada' (Test-Path 'C:\ProgramData\Warnet\customer-pc.marker')
    Check 'catatan nilai lama ada (hanya admin)' (Test-Path 'C:\ProgramData\Warnet\agent-undo.json')
    reg.exe load HKU\WarnetTest C:\Users\Pelanggan\NTUSER.DAT | Out-Null
    $hk = 'Registry::HKEY_USERS\WarnetTest'
    Check 'Pelanggan: Task Manager mati' ((Reg "$hk\Software\Microsoft\Windows\CurrentVersion\Policies\System" 'DisableTaskMgr') -eq 1)
    Check 'Pelanggan: Control Panel/Settings mati' ((Reg "$hk\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer" 'NoControlPanel') -eq 1)
    Check 'Pelanggan: Registry mati' ((Reg "$hk\Software\Microsoft\Windows\CurrentVersion\Policies\System" 'DisableRegistryTools') -eq 1)
    Check 'Pelanggan: CMD = 2 (.bat tetap jalan)' ((Reg "$hk\Software\Policies\Microsoft\Windows\System" 'DisableCMD') -eq 2)
    [gc]::Collect(); reg.exe unload HKU\WarnetTest | Out-Null
    $me = Reg 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Policies\System' 'DisableTaskMgr'
    Check 'akun admin ini TIDAK dibatasi' ($null -eq $me)

    Say 'Upgrade di atas dirinya sendiri...'
    RunSetup $exe @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/SERVER=$Server", '/PCPELANGGAN=ya', "/LOG=$logs\agent-upgrade.log") 'Upgrade' | Out-Null
    $j = Get-Content 'C:\ProgramData\Warnet\agent-undo.json' -Raw | ConvertFrom-Json
    $oldAuto = ($j.Before | Where-Object Name -eq 'AutoAdminLogon').Value
    Check 'upgrade menyimpan nilai lama yang PERTAMA' ("$oldAuto" -eq "$($before['AutoAdminLogon'])") "lama=$oldAuto"
    Check 'service jalan lagi setelah upgrade' ((Get-Service WarnetAgent).Status -eq 'Running')


    if ($Pair) {
        # Pairing test (the Sandbox cannot restart into the Pelanggan account): the service pairs in the background;
        # the lock screen is opened here by hand in this admin session only to SEE the 6-digit code (screenshots in logs).
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing
        function Shot($name) {
            $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
            $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
            [System.Drawing.Graphics]::FromImage($bmp).CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
            $bmp.Save((Join-Path $logs $name), [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
        }
        Start-Sleep 5
        Check 'layar kunci TIDAK muncul di akun admin (hanya untuk Pelanggan)' (-not (Get-Process Warnet.Agent.UI -ErrorAction SilentlyContinue))
        $ok = Test-NetConnection -ComputerName $Server -Port 5000 -InformationLevel Quiet -WarningAction SilentlyContinue
        Say "port 5000 laptop terbuka dari Sandbox: $ok"
        Start-Process 'C:\Program Files\Warnet Agent\ui\Warnet.Agent.UI.exe' -ArgumentList '--kiosk', '--server', "http://${Server}:5000"
        Start-Sleep 10; Shot 'pc11-kode.png'; Say 'Foto layar: pc11-kode.png (ketik kodenya di Pengaturan -> PC)'
        for ($i = 0; $i -lt 90 -and -not (Test-Path 'C:\ProgramData\Warnet\agent.json'); $i++) {
            Start-Sleep 5; if ($i % 6 -eq 5) { Shot 'pc11-kode.png' }
            Copy-Item 'C:\ProgramData\Warnet\logs\agent-service.log' (Join-Path $logs 'agent-service-live.log') -ErrorAction SilentlyContinue
        }
        Check 'PC terdaftar, kunci disimpan (agent.json)' (Test-Path 'C:\ProgramData\Warnet\agent.json')
        $raw = Get-Content 'C:\ProgramData\Warnet\agent.json' -Raw -ErrorAction SilentlyContinue
        Check 'kunci tidak tersimpan sebagai teks biasa' ($raw -and $raw -notmatch '"token":"[A-Za-z0-9+/=]{40,48}"' -and $raw -match 'AQAAANCMnd8')
        Start-Sleep 8; Shot 'pc-terdaftar.png'
        Say 'Upgrade: kunci pendaftaran harus tetap...'
        RunSetup $exe @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/SERVER=$Server", '/PCPELANGGAN=ya', "/LOG=$logs\agent-upgrade2.log") 'Upgrade 2' | Out-Null
        Check 'kunci pendaftaran tetap setelah upgrade' ((Get-Content 'C:\ProgramData\Warnet\agent.json' -Raw) -eq $raw)
        # Keep copying the service log (for "Restart" from the cashier app: real restart on an installed PC).
        for ($i = 0; $i -lt 120; $i++) { Start-Sleep 5; Copy-Item 'C:\ProgramData\Warnet\logs\agent-service.log' (Join-Path $logs 'agent-service-live.log') -ErrorAction SilentlyContinue; if ($i -eq 2) { Say 'SELESAI bagian daftar (Sandbox tetap terbuka 10 menit)' } }
    }
    if (-not $KeepInstalled -and -not $Pair) {
        Say 'Hapus aplikasi (diam: akun Pelanggan tetap)...'
        RunSetup 'C:\Program Files\Warnet Agent\unins000.exe' @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART') 'Uninstall' | Out-Null
        Start-Sleep 3
        $after = @{}; foreach ($n in $names) { $after[$n] = Reg $wl $n }; $after['HideFastUserSwitching'] = Reg $pol 'HideFastUserSwitching'
        Say ("Sesudah: " + (($after.GetEnumerator() | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value)" }) -join '; '))
        $same = -not ($before.Keys | Where-Object { "$($before[$_])" -ne "$($after[$_])" })
        Check 'semua nilai Windows kembali seperti semula' $same
        Check 'service terhapus' (-not (Get-Service WarnetAgent -ErrorAction SilentlyContinue))
        Check 'penanda dan catatan terhapus' (-not (Test-Path 'C:\ProgramData\Warnet\customer-pc.marker') -and -not (Test-Path 'C:\ProgramData\Warnet\agent-undo.json'))
        Check 'akun Pelanggan tetap (default)' ([bool](Get-LocalUser Pelanggan -ErrorAction SilentlyContinue))
        reg.exe load HKU\WarnetTest C:\Users\Pelanggan\NTUSER.DAT | Out-Null
        Check 'pembatasan Pelanggan dicabut' ($null -eq (Reg "$hk\Software\Microsoft\Windows\CurrentVersion\Policies\System" 'DisableTaskMgr'))
        [gc]::Collect(); reg.exe unload HKU\WarnetTest | Out-Null
        Check 'program terhapus' (-not (Test-Path 'C:\Program Files\Warnet Agent\service'))
    }
}
Say ("SELESAI: {0}" -f $(if ($script:fails -eq 0) { 'SEMUA LULUS' } else { "$($script:fails) GAGAL" }))
