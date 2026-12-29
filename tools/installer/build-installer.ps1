# Builds the two setup files (Alur 11 part 2):
#   powershell -ExecutionPolicy Bypass -File tools\installer\build-installer.ps1
#   -> artifacts\installer\WarnetOperatorSetup.exe   (cashier PC)
#   -> artifacts\installer\WarnetAgentSetup.exe      (customer PCs)
# Only BUILDS on this laptop (dotnet publish + Inno Setup compiler from NuGet). It never runs a setup here:
# try them inside Windows Sandbox (tools\sandbox\try-operator-setup.ps1 / try-agent-setup.ps1) or a VM.

param([switch]$PublishOnly)   # -PublishOnly: steps 1-3 only (no Inno Setup)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$pub = Join-Path $root 'artifacts\publish'
$out = Join-Path $root 'artifacts\installer'

# 1. The version: Directory.Build.props is the only place.
$version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Versi di Directory.Build.props tidak valid: '$version'" }
Write-Host "Versi $version"

# 2. Release, self-contained win-x64 (no .NET needed on the PCs).
Remove-Item $pub -Recurse -Force -ErrorAction SilentlyContinue
$common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-v', 'q', '-p:DebugType=none', '-p:GenerateDocumentationFile=false')
dotnet publish (Join-Path $root 'src\Warnet.Operator') @common -o (Join-Path $pub 'operator')
if ($LASTEXITCODE) { throw 'publish Operator gagal' }
# The service is one file: the agent setup extracts it first to check the admin accounts before changing anything.
dotnet publish (Join-Path $root 'src\Warnet.Agent.Service') @common -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o (Join-Path $pub 'agent\service')
if ($LASTEXITCODE) { throw 'publish Agent.Service gagal' }
dotnet publish (Join-Path $root 'src\Warnet.Agent.UI') @common -o (Join-Path $pub 'agent\ui')
if ($LASTEXITCODE) { throw 'publish Agent.UI gagal' }

# 3. Nothing from development may go into a setup. (Debug symbols of packages, e.g. libSkiaSharp.pdb, are just removed.)
Get-ChildItem $pub -Recurse -Filter *.pdb | Remove-Item
$bad = Get-ChildItem $pub -Recurse -File | Where-Object {
    $_.Name -match '\.(db|db-wal|db-shm)$' -or $_.Name -match 'secrets\.json$' -or $_.Name -like 'Warnet.FakeAgent*' -or $_.Name -like '*.Tests.*'
}
if ($bad) { throw "File development ikut ter-publish: $($bad.FullName -join ', ')" }
$ours = Get-ChildItem $pub -Recurse -File -Include 'Warnet.*.dll', 'Warnet.*.exe'
foreach ($word in 'dev-agent-token', 'AddDevPin', 'AddDemoOperators', 'ImportDevPhotos', 'AddDemoMembers', 'SB-Mid-server') {
    $hit = $ours | Where-Object { Select-String -Path $_.FullName -Pattern $word -SimpleMatch -Quiet -Encoding unicode } |
        Select-Object -ExpandProperty Name
    $hit += $ours | Where-Object { Select-String -Path $_.FullName -Pattern $word -SimpleMatch -Quiet } | Select-Object -ExpandProperty Name
    if ($hit) { throw "Kode development '$word' ada di: $($hit -join ', '). Build harus Release." }
}
Write-Host 'Cek: tidak ada database, user-secrets, akun demo, PIN dev atau alat dev.'
if ($PublishOnly) { return }

# 4. Inno Setup compiler from NuGet (build-only; restored into the normal NuGet cache, never installed in Windows).
dotnet restore (Join-Path $PSScriptRoot 'InnoSetup.csproj') -v q
if ($LASTEXITCODE) { throw 'restore Tools.InnoSetup gagal' }
$cache = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { (dotnet nuget locals global-packages --list) -replace '^global-packages:\s*', '' }
$iscc = Get-ChildItem (Join-Path $cache 'tools.innosetup\7.1.1') -Recurse -Filter ISCC.exe | Select-Object -First 1
if (-not $iscc) { throw "ISCC.exe tidak ada di paket Tools.InnoSetup 7.1.1 ($cache)" }

# 5. The two setups.
New-Item -ItemType Directory -Force $out | Out-Null
foreach ($s in @(@{ Iss = 'operator.iss'; Dir = 'operator' }, @{ Iss = 'agent.iss'; Dir = 'agent' })) {
    & $iscc.FullName /Q "/DAppVersion=$version" "/DPublishDir=$(Join-Path $pub $s.Dir)" "/O$out" (Join-Path $root "installer\$($s.Iss)")
    if ($LASTEXITCODE) { throw "Inno Setup gagal untuk $($s.Iss)" }
}
Get-ChildItem $out -Filter *.exe | ForEach-Object { '{0}  {1:N1} MB' -f $_.Name, ($_.Length / 1MB) }
