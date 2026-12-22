# Alur 6 test INSIDE WINDOWS SANDBOX ONLY (refuses to run on the laptop). This script only WATCHES:
# the operator app on the laptop does the actions (start a guest session on this PC, Blokir notepad.exe,
# Kunci, Buka kunci, Restart). Writes LULUS / GAGAL lines + screenshots to the log folder.
param([string]$LogFolder = 'C:\Users\WDAGUtilityAccount\Desktop\warnet-logs')

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\sandbox-guard.ps1"
Assert-InWindowsSandbox

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]

# Waits until a visible element with this AutomationId (and text, wildcards allowed) appears. Keep this file ASCII.
function Wait-Ui([string]$id, [string]$text = $null, [int]$seconds = 300) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty, $id)
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) {
        $el = $AE::RootElement.FindFirst($TS::Descendants, $cond)
        if ($el -and -not $el.Current.IsOffscreen -and (-not $text -or $el.Current.Name -like $text)) { return $el }
        Start-Sleep -Milliseconds 500
    }
    throw "tidak muncul: $id $text"
}
function Save-Screen([string]$name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    [System.Drawing.Graphics]::FromImage($bmp).CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save((Join-Path $LogFolder "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}
function Step([string]$name, [scriptblock]$check) {
    try { $r = & $check; Write-Host "   $name -> LULUS $r" }
    catch { Write-Host "   $name -> GAGAL ($($_.Exception.Message))"; throw }
}

Write-Host "Uji kendali PC (sandbox). Operator di laptop: Mulai Sesi Tamu PC ini, Blokir notepad.exe, Kunci, Buka kunci, Restart."
try {
    Step 'sesi tamu mulai (widget tampil)' { (Wait-Ui 'TimeText').Current.Name }
    Start-Process notepad.exe
    Write-Host "   notepad.exe dibuka, menunggu operator memblokirnya..."
    Step 'notepad.exe ditutup karena diblokir' {
        $until = (Get-Date).AddMinutes(5)
        while ((Get-Process notepad -ErrorAction SilentlyContinue) -and (Get-Date) -lt $until) { Start-Sleep 1 }
        if (Get-Process notepad -ErrorAction SilentlyContinue) { throw 'notepad masih jalan' }
        Start-Process notepad.exe; Start-Sleep 4
        if (Get-Process notepad -ErrorAction SilentlyContinue) { throw 'notepad dibuka lagi tapi tidak ditutup' }
        'dan dibuka lagi -> langsung ditutup lagi'
    }
    Step 'layar PC DIKUNCI OPERATOR' { $el = Wait-Ui 'NoticeTitle' 'PC DIKUNCI OPERATOR'; Start-Sleep 1; Save-Screen 'sandbox-pc-dikunci'; (Wait-Ui 'NoticeTime').Current.Name }
    Step 'buka kunci -> widget lagi' { (Wait-Ui 'TimeText').Current.Name }
    Step 'layar PC SEDANG RESTART' { Wait-Ui 'NoticeTitle' 'PC SEDANG RESTART*' | Out-Null; Start-Sleep 1; Save-Screen 'sandbox-pc-restart'; 'ok' }
    Step 'setelah restart -> main lagi' { Start-Sleep 8; (Wait-Ui 'TimeText' $null 90).Current.Name }
    Write-Host "Uji kendali selesai."
}
catch { Write-Host "Uji kendali berhenti: $_" }
