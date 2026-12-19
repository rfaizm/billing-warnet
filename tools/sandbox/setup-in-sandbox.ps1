# Runs automatically when the Sandbox starts (LogonCommand in the .wsb file). INSIDE WINDOWS SANDBOX ONLY.
#   1. copy the agent to C:\Warnet
#   2. find the laptop's address (the sandbox's gateway)
#   3. hardening
#   4. install + start the Windows Service "WarnetAgent" (it starts the lock screen in kiosk mode)
param([int]$Pc = 3, [int]$Port = 5000)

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
    $bin = "`"$exe`" --pc $Pc --server $server --ui C:\Warnet\ui\Warnet.Agent.UI.exe --log C:\Warnet\logs"
    sc.exe create WarnetAgent binPath= $bin start= auto DisplayName= "Warnet Agent (PC $Pc)" | Write-Host
    sc.exe failure WarnetAgent reset= 60 actions= restart/2000 | Write-Host
    sc.exe start WarnetAgent | Write-Host

    # Copy the service log to the shared logs folder every few seconds (the service runs as SYSTEM).
    Start-Job -ScriptBlock {
        param($from, $to)
        while ($true) { Copy-Item $from $to -Force -ErrorAction SilentlyContinue; Start-Sleep 3 }
    } -ArgumentList 'C:\Warnet\logs\agent-service.log', (Join-Path $logs 'agent-service.log') | Out-Null
    Write-Host "Selesai."
}
catch { Write-Host "GAGAL: $_" }
finally { Stop-Transcript | Out-Null }

# Keep this window alive (hidden behind the kiosk) so the log-copy job keeps running.
while ($true) { Start-Sleep 60 }
