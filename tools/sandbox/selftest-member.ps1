# Automatic member test INSIDE WINDOWS SANDBOX ONLY (refuses to run on the laptop).
# Uses the dev member nanda/1234 (Debug operator app seeds it).
#   lock screen -> login nanda -> "HALO, NANDA" -> MULAI MAIN -> widget -> Keluar -> lock screen again
# Writes LULUS / GAGAL lines to the setup log. Keys typed here only reach the Sandbox.

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\sandbox-guard.ps1"
Assert-InWindowsSandbox

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms
$AE = [System.Windows.Automation.AutomationElement]
$TS = [System.Windows.Automation.TreeScope]

function Find-Ui([string]$by, [string]$value, [int]$seconds = 30) {
    $prop = if ($by -eq 'id') { $AE::AutomationIdProperty } else { $AE::NameProperty }
    $cond = New-Object System.Windows.Automation.PropertyCondition($prop, $value)
    $until = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $until) {
        $el = $AE::RootElement.FindFirst($TS::Descendants, $cond)
        if ($el -and -not $el.Current.IsOffscreen) { return $el }
        Start-Sleep -Milliseconds 500
    }
    throw "tidak ketemu: $value"
}
function Set-Ui($el, [string]$text) { $el.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text) }
function Click-Ui($el) {
    try { $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
    catch { [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($el).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
}
function Step([string]$name, [scriptblock]$check) {
    try { $r = & $check; Write-Host "   $name -> LULUS $r" }
    catch { Write-Host "   $name -> GAGAL ($($_.Exception.Message))"; throw }
}

Write-Host "Uji member (sandbox):"
try {
    Step 'layar kunci tampil' { Find-Ui id 'MemberUserBox' 90 | Out-Null }
    Step 'login nanda' {
        Set-Ui (Find-Ui id 'MemberUserBox') 'nanda'
        Set-Ui (Find-Ui id 'MemberPassBox') '1234'
        Click-Ui (Find-Ui name 'MASUK')
        (Find-Ui id 'HelloText' 15).Current.Name
    }
    Step 'saldo Regular' { (Find-Ui id 'BalanceText').Current.Name }
    Step 'MULAI MAIN -> widget' {
        Click-Ui (Find-Ui name 'MULAI MAIN')
        Start-Sleep 3
        "$((Find-Ui id 'WhoText' 15).Current.Name) $((Find-Ui id 'TimeText').Current.Name)"
    }
    Step 'Keluar -> layar kunci lagi' {
        Click-Ui (Find-Ui name 'Keluar')
        Start-Sleep 2
        [System.Windows.Forms.SendKeys]::SendWait('{ENTER}')   # "Yes" on the confirm box (inside the Sandbox)
        Find-Ui id 'MemberUserBox' 15 | Out-Null
    }
    Write-Host "   Uji member: SEMUA LULUS"
}
catch { Write-Host "   Uji member: GAGAL" }
