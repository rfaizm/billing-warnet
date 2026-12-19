# Lock down the customer PC session. INSIDE WINDOWS SANDBOX ONLY (refuses to run on the laptop).
# Everything here is wiped when the Sandbox window is closed.
#
# What it does (for the logged-in user):
#   - Task Manager off            (Ctrl+Alt+Del -> Task Manager does nothing)
#   - "Lock" and "Change a password" off in the Ctrl+Alt+Del screen
#   - Win+R (Run) off, Windows-key shortcuts off
# The lock screen app (kiosk mode) also blocks Win / Alt+Tab / Alt+F4 while it is showing.

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\sandbox-guard.ps1"
Assert-InWindowsSandbox

function Set-Policy([string]$Path, [string]$Name, [int]$Value) {
    New-Item -Path $Path -Force | Out-Null
    New-ItemProperty -Path $Path -Name $Name -Value $Value -PropertyType DWord -Force | Out-Null
    Write-Host "  $Path\$Name = $Value"
}

Write-Host "Hardening (sandbox):"
$system = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Policies\System'
$explorer = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer'
Set-Policy $system 'DisableTaskMgr' 1
Set-Policy $system 'DisableLockWorkstation' 1
Set-Policy $system 'DisableChangePassword' 1
Set-Policy $explorer 'NoRun' 1
Set-Policy $explorer 'NoWinKeys' 1

# Explorer reads the Explorer policies when it starts.
Stop-Process -Name explorer -Force -ErrorAction SilentlyContinue
Write-Host "Hardening selesai."
