@echo off
rem DI DALAM WINDOWS SANDBOX SAJA, setelah WarnetAgentSetup selesai (jawab "Tidak, restart nanti").
rem Di PC sungguhan layar ini muncul sendiri setelah restart, di akun Pelanggan. Sandbox Windows 10 tidak bisa restart,
rem jadi layar kunci dibuka di sini dengan tangan, hanya untuk melihat kode "PC BELUM TERDAFTAR".
if /I not "%USERNAME%"=="WDAGUtilityAccount" (echo Hanya untuk di dalam Windows Sandbox. & pause & exit /b 1)
if not exist "C:\Program Files\Warnet Agent\ui\Warnet.Agent.UI.exe" (echo Pasang dulu WarnetAgentSetup. & pause & exit /b 1)
powershell -NoProfile -Command "$g=(Get-NetRoute -DestinationPrefix '0.0.0.0/0' | Sort-Object RouteMetric | Select-Object -First 1).NextHop; Start-Process 'C:\Program Files\Warnet Agent\ui\Warnet.Agent.UI.exe' -ArgumentList '--kiosk','--server',('http://'+$g+':5000')"
