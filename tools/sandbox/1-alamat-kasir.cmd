@echo off
rem DI DALAM WINDOWS SANDBOX SAJA. Menampilkan alamat laptop (= komputer kasir) seperti terlihat dari Sandbox.
if /I not "%USERNAME%"=="WDAGUtilityAccount" (echo Hanya untuk di dalam Windows Sandbox. & pause & exit /b 1)
powershell -NoProfile -Command "$g=(Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Sort-Object RouteMetric | Select-Object -First 1).NextHop; Write-Host ''; Write-Host ('  Alamat komputer kasir untuk setup:  ' + $g) -ForegroundColor Yellow; Write-Host ''; $ok=Test-NetConnection $g -Port 5000 -InformationLevel Quiet -WarningAction SilentlyContinue; if ($ok) { Write-Host '  Port 5000 terbuka: aplikasi kasir bisa dihubungi.' -ForegroundColor Green } else { Write-Host '  Port 5000 BELUM bisa dihubungi: aplikasi kasir di laptop sudah dibuka dengan WARNET_URLS?' -ForegroundColor Red }"
echo.
pause
