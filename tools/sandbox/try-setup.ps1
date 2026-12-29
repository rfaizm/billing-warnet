# Opens Windows Sandbox with one of the setup files (Alur 11 part 2). The laptop itself is never changed:
# the setup runs INSIDE the Sandbox, the setup files are mapped read-only.
#
#   powershell -ExecutionPolicy Bypass -File tools\sandbox\try-setup.ps1 -Setup Operator
#   powershell -ExecutionPolicy Bypass -File tools\sandbox\try-setup.ps1 -Setup Agent
#   ... -SelfTest   automatic test run inside the Sandbox (install, upgrade over itself, uninstall, values back);
#                   result in artifacts\sandbox-setup\logs\selftest-<setup>.log
#   ... -Server 172.x.x.1   Agent: the cashier address the self-test pairs with (default: this laptop as seen from the Sandbox)
# Build the setups first: tools\installer\build-installer.ps1
param([Parameter(Mandatory)][ValidateSet('Operator', 'Agent')][string]$Setup, [switch]$SelfTest, [string]$Server = '', [switch]$Pair)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$installer = Join-Path $root 'artifacts\installer'
$exe = Join-Path $installer "Warnet$($Setup)Setup.exe"
if (-not (Test-Path $exe)) { throw "Belum ada $exe. Jalankan dulu: powershell -ExecutionPolicy Bypass -File tools\installer\build-installer.ps1" }

$out = Join-Path $root 'artifacts\sandbox-setup'
$scripts = Join-Path $out 'scripts'
$logs = Join-Path $out 'logs'
New-Item -ItemType Directory -Force $scripts, $logs | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'sandbox-guard.ps1'), (Join-Path $PSScriptRoot 'setup-selftest.ps1'), (Join-Path $PSScriptRoot '1-alamat-kasir.cmd'), (Join-Path $PSScriptRoot '2-lihat-layar-pc.cmd') $scripts -Force

$desk = 'C:\Users\WDAGUtilityAccount\Desktop'
$command = if ($SelfTest) {
    "powershell.exe -ExecutionPolicy Bypass -File $desk\scripts\setup-selftest.ps1 -Setup $Setup -Server `"$Server`"$(if ($Pair) { ' -Pair' })"
} else {
    "$desk\installer\Warnet$($Setup)Setup.exe"
}

$wsb = @"
<Configuration>
  <MemoryInMB>4096</MemoryInMB>
  <Networking>Enable</Networking>
  <MappedFolders>
    <MappedFolder><HostFolder>$installer</HostFolder><SandboxFolder>$desk\installer</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$scripts</HostFolder><SandboxFolder>$desk\scripts</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$logs</HostFolder><SandboxFolder>$desk\logs</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>$command</Command></LogonCommand>
</Configuration>
"@
$file = Join-Path $out ("try-{0}{1}.wsb" -f $Setup.ToLower(), $(if ($SelfTest) { '-selftest' } else { '' }))
Set-Content $file $wsb -Encoding utf8
Write-Host "Membuka Windows Sandbox: $file"
Start-Process $file
