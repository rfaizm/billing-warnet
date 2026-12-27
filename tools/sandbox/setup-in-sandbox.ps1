# Runs automatically when the Sandbox starts (LogonCommand in the .wsb file). INSIDE WINDOWS SANDBOX ONLY.
#   1. copy the agent to C:\Warnet
#   2. find the laptop's address (the sandbox's gateway)
#   3. hardening
#   4. install + start the Windows Service "WarnetAgent" (it starts the lock screen in kiosk mode)
param([int]$Pc = 3, [int]$Port = 5000, [switch]$SelfTest, [switch]$Kendali, [switch]$Pair)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\sandbox-guard.ps1"
Assert-InWindowsSandbox

$desktop = [Environment]::GetFolderPath('Desktop')
$src = Join-Path $desktop 'warnet-app'      # mapped read-only from the laptop
$logs = Join-Path $desktop 'warnet-logs'    # mapped read-write: logs can be read on the laptop
Start-Transcript -Path (Join-Path $logs 'setup.log') -Append | Out-Null

try {
    Write-Host "1. Salin agent ke C:\Warnet"
    New-Item -ItemType Directory -Force 'C:\Warnet' | Out-Null
    Copy-Item (Join-Path $src 'service') 'C:\Warnet\service' -Recurse -Force
    Copy-Item (Join-Path $src 'ui') 'C:\Warnet\ui' -Recurse -Force

    Write-Host "2. Alamat laptop (gateway sandbox)"
    $gateway = (Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Sort-Object RouteMetric | Select-Object -First 1).NextHop
    $server = "http://${gateway}:$Port"
    Write-Host "   server = $server"
    $ok = Test-NetConnection -ComputerName $gateway -Port $Port -InformationLevel Quiet -WarningAction SilentlyContinue
    Write-Host "   port $Port terbuka dari sandbox: $ok"

    Write-Host "3. Hardening"
    & (Join-Path $PSScriptRoot 'hardening.ps1')

    Write-Host "4. Pasang Windows Service WarnetAgent (PC $Pc)"
    $exe = 'C:\Warnet\service\Warnet.Agent.Service.exe'
    $bin = "`"$exe`" --pc $Pc --server $server --ui C:\Warnet\ui\Warnet.Agent.UI.exe --log C:\Warnet\logs$(if ($Pair) { ' --pair true' })"
    sc.exe create WarnetAgent binPath= $bin start= auto DisplayName= "Warnet Agent (PC $Pc)" | Write-Host
    sc.exe failure WarnetAgent reset= 60 actions= restart/2000 | Write-Host
    sc.exe start WarnetAgent | Write-Host

    # Copy the service log and the lock screen log to the shared logs folder every few seconds.
    $uiLog = Join-Path $env:LOCALAPPDATA 'Warnet\agent-ui.log'
    Start-Job -ScriptBlock {
        param($serviceLog, $uiLog, $toFolder)
        while ($true) {
            Copy-Item $serviceLog (Join-Path $toFolder 'agent-service.log') -Force -ErrorAction SilentlyContinue
            Copy-Item $uiLog (Join-Path $toFolder 'agent-ui.log') -Force -ErrorAction SilentlyContinue
            Start-Sleep 3
        }
    } -ArgumentList 'C:\Warnet\logs\agent-service.log', $uiLog, $logs | Out-Null

    Write-Host "5. Uji otomatis: buka Task Manager, harus langsung tertutup"
    Start-Sleep 10
    Start-Process taskmgr.exe -ErrorAction SilentlyContinue
    Start-Sleep 4
    $still = Get-Process -Name Taskmgr -ErrorAction SilentlyContinue
    Write-Host ("   Task Manager masih terbuka setelah 4 detik: {0}  ->  {1}" -f [bool]$still, $(if ($still) { 'GAGAL' } else { 'LULUS' }))

    if ($SelfTest) {
        Write-Host "6. Uji otomatis member (nanda/1234)"
        & (Join-Path $PSScriptRoot 'selftest-member.ps1')
    }
    if ($Kendali) {
        Write-Host "7. Uji kendali PC (Alur 6), aksi dari operator di laptop"
        & (Join-Path $PSScriptRoot 'selftest-kendali.ps1') -LogFolder $logs
    }
    Write-Host "Selesai."
}
catch { Write-Host "GAGAL: $_" }
finally { Stop-Transcript | Out-Null }

# Keep this window alive (hidden behind the kiosk) so the log-copy job keeps running.
while ($true) { Start-Sleep 60 }
