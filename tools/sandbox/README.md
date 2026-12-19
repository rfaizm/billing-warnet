# Uji PC pelanggan di Windows Sandbox (Alur 3c)

Windows Sandbox = Windows kecil sekali pakai. Ditutup = semua isinya hilang. Laptop tetap aman:
semua script yang mengubah Windows (service, hardening) **menolak jalan di luar Sandbox**.

## Sekali saja: build

Di folder repo (laptop). Ini hanya membuat file di `artifacts\sandbox\`, tidak mengubah Windows:

```
powershell -ExecutionPolicy Bypass -File tools\sandbox\build-sandbox.ps1 -Pc 3
```

Ulangi setelah kode agent berubah.

Mau Sandbox sekalian menguji member otomatis (login nanda/1234 → MULAI MAIN → Keluar)?
Tambahkan `-SelfTest`. Hasil LULUS / GAGAL ada di `artifacts\sandbox\warnet-logs\setup.log`.

## Setiap kali mau mencoba

1. Jalankan aplikasi operator supaya bisa dihubungi dari Sandbox:
   ```
   $env:WARNET_URLS = "http://0.0.0.0:5000"; dotnet run --project src/Warnet.Operator
   ```
   (Mau coba tanpa mengubah data asli? Tambahkan dulu `$env:WARNET_DB = "E:\coba\test.db";`)
2. Login di operator dan buka shift.
3. Klik dua kali `artifacts\sandbox\warnet-pc03.wsb`. Tunggu ±1 menit: Sandbox memasang service,
   lalu layar kunci PC 03 muncul penuh satu layar.
4. Di operator: jual tiket Regular. Di Sandbox: **PAKAI TIKET** → kode + PIN.
5. Jadikan Sandbox **layar penuh**: klik di dalam Sandbox lalu tekan **Ctrl+Alt+Break**. Taskbar / Start menu
   laptop tidak dihitung (laptop memang tidak dikunci). Lalu coba: Alt+Tab, tombol Windows, Alt+F4 saat layar
   kunci tampil (harus tidak bisa). Setelah login tiket: klik kanan taskbar Sandbox (tidak ada menu),
   Ctrl+Shift+Esc / Ctrl+Alt+End → Task Manager (tidak terbuka, atau langsung tertutup).
6. Selesai: tutup jendela Sandbox. Semua hilang.

## Kalau layar kunci menulis "Menghubungkan ke server…" terus

Lihat `artifacts\sandbox\warnet-logs\setup.log`. Kalau tertulis `port 5000 terbuka dari sandbox: False`,
Windows Firewall laptop memblokir. Jalankan SENDIRI di PowerShell (Run as administrator), sekali saja.
Aturan ini hanya untuk alamat Sandbox (172.16.0.0/12), bukan jaringan Wi-Fi:

```
New-NetFirewallRule -DisplayName "Warnet dev: Sandbox ke operator (TCP 5000)" -Direction Inbound -Protocol TCP -LocalPort 5000 -RemoteAddress 172.16.0.0/12 -Action Allow
```

Hapus lagi nanti dengan:
```
Remove-NetFirewallRule -DisplayName "Warnet dev: Sandbox ke operator (TCP 5000)"
```

## Log

- `artifacts\sandbox\warnet-logs\setup.log` — langkah setup di Sandbox
- `artifacts\sandbox\warnet-logs\agent-service.log` — Windows Service (koneksi, pipe, layar kunci, Task Manager ditutup)
- `artifacts\sandbox\warnet-logs\agent-ui.log` — layar kunci (start, keluar, error)
