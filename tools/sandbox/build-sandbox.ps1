# Runs ON THE LAPTOP. Only builds files; it does NOT change Windows.
#   powershell -ExecutionPolicy Bypass -File tools\sandbox\build-sandbox.ps1 -Pc 3
# Makes artifacts\sandbox\ (git-ignored):
#   warnet-app\service   Windows Service (self-contained: no .NET install needed in the sandbox)
#   warnet-app\ui        lock screen
#   warnet-app\scripts   setup + hardening (they refuse to run outside the sandbox)
#   warnet-logs\         the sandbox writes its logs here
#   warnet-pcNN.wsb      double-click to start the test
# Mapped folders show up on the sandbox desktop with the same names (warnet-app, warnet-logs).
# -SelfTest: the Sandbox also runs the automatic member test (tools/sandbox/selftest-member.ps1).
# -Kendali:  the Sandbox also watches the Alur 6 test (tools/sandbox/selftest-kendali.ps1); the operator does the actions.
# Alur 11: -Pair = the PC starts unregistered ("PC BELUM TERDAFTAR" + 6-digit code); register it in Pengaturan -> PC.
param([int]$Pc = 3, [switch]$SelfTest, [switch]$Kendali, [switch]$Pair)

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$out = Join-Path $root 'artifacts\sandbox'
$app = Join-Path $out 'warnet-app'
$logs = Join-Path $out 'warnet-logs'

Write-Host "Build ke $out"
Remove-Item $app -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish (Join-Path $root 'src\Warnet.Agent.Service') -c Debug -r win-x64 --self-contained -o (Join-Path $app 'service') -v q
if ($LASTEXITCODE -ne 0) { throw "publish service gagal" }
dotnet publish (Join-Path $root 'src\Warnet.Agent.UI') -c Debug -r win-x64 --self-contained -o (Join-Path $app 'ui') -v q
if ($LASTEXITCODE -ne 0) { throw "publish UI gagal" }

New-Item -ItemType Directory -Force (Join-Path $app 'scripts'), $logs | Out-Null
Copy-Item (Join-Path $PSScriptRoot '*.ps1') (Join-Path $app 'scripts') -Exclude 'build-sandbox.ps1'

$wsb = @"
<Configuration>
  <MemoryInMB>3072</MemoryInMB>
  <Networking>Enable</Networking>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$app</HostFolder>
      <ReadOnly>true</ReadOnly>
    </MappedFolder>
    <MappedFolder>
      <HostFolder>$logs</HostFolder>
      <ReadOnly>false</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>powershell.exe -ExecutionPolicy Bypass -WindowStyle Minimized -File C:\Users\WDAGUtilityAccount\Desktop\warnet-app\scripts\setup-in-sandbox.ps1 -Pc $Pc$(if ($SelfTest) { ' -SelfTest' })$(if ($Kendali) { ' -Kendali' })$(if ($Pair) { ' -Pair' })</Command>
  </LogonCommand>
</Configuration>
"@
$file = Join-Path $out ("warnet-pc{0:00}.wsb" -f $Pc)
Set-Content $file $wsb -Encoding utf8
Write-Host "Siap: $file"
