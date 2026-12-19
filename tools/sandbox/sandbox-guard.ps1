# SAFETY GUARD. Dot-source this file, then call Assert-InWindowsSandbox at the top of any script
# that changes Windows (service, hardening). It stops the script on the developer laptop.

function Test-InWindowsSandbox {
    # Windows Sandbox always logs in as "WDAGUtilityAccount", and it has no E: drive with our repo.
    $sandboxUser = $env:USERNAME -eq 'WDAGUtilityAccount'
    $noRepo = -not (Test-Path 'E:\Project\warnet-billing')
    return ($sandboxUser -and $noRepo)
}

function Assert-InWindowsSandbox {
    if (-not (Test-InWindowsSandbox)) {
        throw "STOP: script ini hanya boleh jalan DI DALAM Windows Sandbox (bukan di laptop). Tidak ada yang diubah."
    }
}
