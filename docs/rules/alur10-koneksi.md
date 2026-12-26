# Alur 10 — Koneksi putus, aplikasi operator tutup, internet mati (brief kode, prototype disetujui Faiz 26 Des 2026)

Dibangun bertahap: 10a aturan + server, 10b layar operator + aplikasi (tray, crash), 10c layar PC + alat tes. Commit lokal.

## A. PC terputus (LAN)

1. PC kirim heartbeat tiap 5 detik; tanpa heartbeat 15 detik = terputus. Waktu sesi **berhenti**. Waktu yang sempat
   terpotong antara heartbeat terakhir dan saat ketahuan (±15 detik) **dikembalikan** (maks. 60 detik).
2. Batas sambung lagi: bawaan **10 menit**, owner bisa ubah di Pengaturan "Koneksi putus" (5 / 10 / 15 / 30 menit,
   disimpan di database, dicatat di log). Tersambung lagi sebelum batas: sesi lanjut tanpa login, PC menampilkan
   "Tersambung lagi. Waktu kamu tidak berkurang."
3. Lewat batas, **member atau tiket**: sesi selesai, sisa waktu tetap di akun / tiket. Saat PC kembali, layar kunci:
   "Koneksi terputus terlalu lama. Sisa waktu kamu sudah disimpan di tiket / akun member. Silakan login lagi."
   (catatan hilang saat ada sesi baru di PC itu).
4. Lewat batas, **tamu tanpa tiket**: TIDAK diakhiri, status **"Perlu keputusan"**. Operator memilih: Pindah ke PC lain
   (kelas sama) / Jadikan tiket / Akhiri sesi (konfirmasi: sisa waktu hilang). PC kembali sebelum dipilih → sesi lanjut.
   Ketiga tombol juga ada sebelum batas ("Jadikan tiket" hanya untuk tamu tanpa tiket).
5. **Tiket pengganti**: Rp0, kelas sama, berlaku minimal 24 jam, dicetak seperti tiket biasa dengan judul
   "TIKET PENGGANTI" dan PC asal. Jam sisa **dipindah** dari sesi ke tiket (dibulatkan ke menit penuh, untung
   pelanggan). Bukan penjualan: tidak ada pembayaran, tidak masuk pendapatan atau kas. Dicatat di audit log.
6. Masa berlaku paket (tanggal) tetap berjalan selama terputus.
7. Akhiri / Jadikan tiket dicek di dalam kunci tulis: kalau PC sudah tersambung lagi (misalnya selama kotak
   konfirmasi terbuka), tidak ada yang diubah dan muncul "PC sudah tersambung lagi…".
8. Keputusan dengan aturan lama:
   - Masa tenggang / Dikunci operator: keadaan tetap seperti saat putus (hitungan tenggang ikut berhenti).
   - PC ditahan antrean: orangnya kembali ke urutan depan (Alur 9 FR-W9).
   - Sesi tunggu yang sudah dibayar (PC mati): mulai saat PC tersambung (seperti Alur 6d), tidak dihitung terputus.
   - PC sedang Restart (Alur 6): jeda restart yang dipakai, bukan aturan terputus.
   - Sesi selesai karena batas / Akhiri / Jadikan tiket: **pesanan tunai** dari PC itu dibatalkan (belum ada uang).
     **QRIS yang terbuka tidak dibatalkan** saat itu, karena mungkin sudah dibayar: pengecekan pembayaran
     menyelesaikannya (jam masuk ke tiket / akun member, makanan tetap dibuat). Stok makanan yang ditahan QR
     lepas sendiri saat QR kedaluwarsa. Pesanan yang sudah dibayar tidak pernah hilang.
9. Pindah PC dengan alasan "PC rusak" langsung menandai PC lama "Perlu dicek" (terlihat saat PC itu kembali).

## B. Tampilan operator

10. Kartu PC: "Terputus" + pelanggan + "Waktu berhenti · hh:mm:ss" (oranye), atau "Perlu keputusan" (merah).
    PC yang memang mati (tanpa sesi) tetap "Offline". Panel: lama terputus, sisa waktu (berhenti), yang terjadi di batas,
    daftar cek kabel (PC menyala? kabel LAN? lampu switch?), tombol aksi.
11. 3 PC atau lebih terputus bersamaan: satu peringatan dengan daftar PC, "Kemungkinan switch atau kabel utama".
    Peringatan lain berisi PC yang perlu keputusan (bisa diklik). Tanpa animasi kedip.

## C. Layar PC (PC-10)

12. Logo, cincin biru-emas, "MENGHUBUNGKAN KE SERVER…", "Tenang, waktu kamu tidak berkurang selama layar ini
    tampil.", sisa waktu terakhir (diam), "Koneksi terputus · mencoba lagi (n)", "Lebih dari 2 menit? Panggil
    operator.", tanpa tombol. PC kosong: "PC ini belum bisa dipakai." Aplikasi pelanggan tetap terbuka di belakang.

## D. Aplikasi operator

13. ✕ jendela = sembunyi ke tray; server dan PC tetap jalan. Menu tray: "Buka aplikasi", "Tutup aplikasi…"
    (password operator, jumlah PC dipakai, "Semua PC akan terkunci"). Menjalankan aplikasi kedua kali membuka
    jendela yang tersembunyi.
14. Aplikasi ditutup / crash / mati listrik: PC menampilkan PC-10, waktu berhenti, tidak ada sesi yang berakhir karena itu,
    berapa lama pun. Saat aplikasi jalan lagi: sesi lanjut dari database tanpa potongan, PC tersambung dan lanjut walau
    operator belum login, shift tetap terbuka. Semua sesi mendapat batas sambung lagi yang **baru, dihitung dari saat
    aplikasi jalan**. Jam disimpan tiap detik (kill paksa kehilangan < 1 detik, tidak pernah merugikan pelanggan).
15. Setelah login: catatan yang bisa ditutup: berapa lama aplikasi mati, ditutup / crash / mati mendadak, berapa PC kembali.
16. Crash: dicatat di file log (folder data, `logs\crash.log`) lalu aplikasi jalan ulang sendiri, maksimal 3 kali dalam
    5 menit. Tidak memakai Task Scheduler, Run key, atau service (itu Alur 11 / installer).
17. Layar TV ada di aplikasi yang sama: kalau aplikasi mati, TV juga tertutup (tidak perlu "Sebentar ya…").

## E. Internet mati

18. Cek ringan (HEAD ke alamat gateway pembayaran, tanpa data pribadi) tiap 20 detik, tiap 10 detik saat mati,
    di belakang layar. Bar atas: "Internet: Online / Mati".
19. Internet mati atau kunci Midtrans belum diisi: tombol QRIS mati, "QRIS tidak tersedia. Pakai tunai."
    (makanan dari PC tetap memakai teks FR-F10). Tunai dan sesi jalan normal.
20. QRIS yang sedang terbuka saat internet mati: "Pembayaran sedang dicek, jangan bayar dua kali". Tidak pernah
    dibatalkan, kedaluwarsa, atau diganti tunai sebelum statusnya dicek ke gateway. Dicek otomatis saat internet kembali,
    diselesaikan tepat sekali. Tersimpan di database (tetap ada walau aplikasi dibuka ulang).

## Khusus Debug (tidak ada di Release)

- FakeAgent: `putus 7`, `sambung 7`, `putus 1-6`, `sambung semua`.
- Saklar "internet mati" (klik chip Internet di bar atas), tombol simulasi crash di Pengaturan.
- `WARNET_RECONNECT_WINDOW_SECONDS=60` untuk memendekkan batas sambung lagi.
