# Alur 9 — Antrean (aturan dari brief kode, prototype disetujui Faiz 25 Des 2026)

Dibangun bertahap: 9a aturan + server, 9b layar operator, 9c layar TV, 9d layar PC. Commit lokal per tahap, tes hijau.

## Data

1. Satu baris antrean: **nama panggilan** (2–20 huruf, spasi dirapikan), **No HP** (boleh kosong, hanya angka,
   9–14 digit, spasi/strip dibuang), **kelas** (Regular / Premium / VIP), **daftar lewat** (Walk-in / WhatsApp),
   waktu dibuat, urutan, status, PC, batas waktu tahan, sudah "+5 menit" atau belum, operator, waktu selesai.
2. Status: **Menunggu** → **Dipanggil** (PC ditahan) → **Datang** (sudah di kasir) → **Selesai** (sesi mulai di PC itu).
   Dipanggil / Datang lalu waktu habis atau "Lewati" → **Terlewat**. "Hapus" → **Dihapus**.
   Baris tidak pernah dihapus dari database (riwayat).
3. Nama sama + kelas sama di antrean aktif ditolak:
   `"Rizal" sudah ada di antrean VIP. Tambahkan pembeda, contoh: Rizal 2.` (huruf besar/kecil dianggap sama).

## Menahan PC (server yang memutuskan)

4. PC sebuah kelas **kosong** (tidak ada sesi, tersambung, bukan "Perlu dicek", tidak restart / dimatikan, tidak
   "dilepas") dan ada yang menunggu → PC ditahan untuk **orang pertama** kelas itu selama waktu tahan
   (bawaan **5 menit**). Beberapa PC kosong → nomor PC terkecil dulu.
5. Dicek **setiap detik** di dalam jam sesi (kunci tulis yang sama dengan login dan penjualan), jadi semua cara PC
   jadi kosong ikut: keluar, masa tenggang habis, logout paksa, pindah PC, PC tersambung, "Perlu dicek" dihapus,
   transaksi dibatalkan. Satu PC tidak pernah ditahan untuk dua orang (juga dijaga indeks unik database), satu orang
   tidak pernah menahan dua PC.
6. Tidak ditahan selama di PC itu ada yang sedang login member (layar saldo), daftar member, punya pesanan tunai
   terbuka, QRIS terbuka, atau dialog bayar operator untuk PC itu terbuka.
7. Tambah antrean saat ada PC kelas itu kosong: boleh. Dialog dulu bilang ada berapa PC kosong dan
   "Tidak perlu antre" kalau orangnya sudah di sini; kalau tetap disimpan, PC langsung ditahan.

## Dipanggil

8. **SUDAH DATANG**: status Datang, PC dijaga lagi satu waktu tahan penuh, panel PC itu di Dashboard terbuka,
   tombol jual terbuka. Sesi mulai di PC itu (tamu, tiket, atau member) → **Selesai**.
   Tiket dijual dari panel itu → waktu jaga mulai lagi dari awal. Waktu berhenti selama dialog bayar untuk PC itu terbuka.
9. **+5 menit** (sepanjang waktu tahan di Pengaturan): sekali per panggilan.
10. **Lewati** → Terlewat, orang berikutnya dipanggil di **PC yang sama** dengan waktu baru.
    Waktu habis (Dipanggil atau Datang) → sama.
11. **Lepas PC ini**: orangnya kembali menunggu di **urutan paling depan**; PC boleh dipakai siapa saja dan tidak
    ditahan otomatis lagi sampai PC itu dipakai (ada sesi), atau operator klik **Tahan lagi**.
12. PC offline / rusak / dimatikan / restart saat ditahan → orangnya kembali ke urutan depan, **tidak pernah Terlewat**.
13. **Masukkan lagi** (Terlewat) → kembali menunggu di urutan **paling belakang**.
14. **Hapus** (hanya yang menunggu) dengan kotak konfirmasi.

## PC yang ditahan

15. Login tiket, login member, mulai main member, dan daftar member **ditolak oleh server** (bukan cuma disembunyikan).
    Layar PC: "PC INI SEDANG DITAHAN · Untuk pelanggan yang antre. Login di PC ini belum bisa. Namamu dipanggil?
    Datang ke kasir dulu." Setelah "Sudah datang" layar kunci biasa kembali.
16. Pindah PC (tujuan) dan Mulai Sesi Langsung dari Penjualan tidak bisa memakai PC yang ditahan. Server menolak
    penjualan sesi di PC yang masih Dipanggil (belum datang).

## Bertahan dan tutup hari

17. Antrean tetap ada saat ganti shift dan saat aplikasi ditutup lalu dibuka lagi (batas waktu tahan disimpan).
    Setelah aplikasi dibuka lagi, tahanan yang sudah lewat **diberi waktu tahan baru** (tidak semua jadi Terlewat).
    30 detik pertama setelah aplikasi dibuka, PC yang belum tersambung lagi tidak membuat orangnya kembali ke depan.
18. Setelah tutup hari (aturan sama dengan paket 1 Jam: 23:59:59 WIB hari antrean dibuat) antrean aktif
    dikosongkan (status Dihapus, catatan "tutup hari"), riwayat tetap ada.

## Layar

19. Menu **Antrean**: tiga kolom (Regular / Premium / VIP), "n menunggu", jumlah PC kosong atau
    "Paling cepat kosong: PC 06 · ± 25 mnt"; kartu #1 #2 #3 (nama, daftar lewat, No HP, menit menunggu);
    kartu dipanggil emas + hitung mundur + SUDAH DATANG / +5 menit / Lewati; kartu datang hijau + "Buka panel PC";
    bagian TERLEWAT + "Masukkan lagi"; "Selesai hari ini"; tombol "+ Tambah antrean" dan "Tampilkan di TV".
20. Sidebar: angka = yang menunggu + dipanggil, emas kalau ada yang harus dipanggil. Bar atas: "Panggil n".
    PC ditahan → pesan + bunyi notifikasi yang sama dengan pesanan makanan.
21. Dashboard: kartu "Ditahan" + nama + hitung mundur; hitungan "Kosong · n ditahan" (yang ditahan tidak dihitung
    Kosong). Panel PC yang ditahan: nama, daftar lewat, No HP, hitung mundur, SUDAH DATANG / +5 menit / Lewati /
    Lepas PC ini; tombol jual tersembunyi sampai orangnya datang.
22. Pengaturan (PIN owner): "Lama PC ditahan untuk antrean" 3 / 5 / 10 / 15 menit, berlaku untuk tahanan berikutnya,
    perubahan dicatat di log.
23. **Layar TV**: jendela terpisah (pilih monitor kedua kalau ada), layar penuh dengan F11 atau tombol, Esc untuk keluar
    layar penuh, hanya tampilan: logo, DAFTAR ANTREAN, jam, tiga kolom dengan "PC kosong: n", yang dipanggil menyala
    "SILAKAN KE KASIR / PC 22 · 04:10", daftar tunggu bernomor, "+n orang lagi", pita emas
    "Paket 100 Jam Regular Rp600.000 · Hemat Rp200.000 · Khusus member" dari harga paket asli.
    **Tidak pernah menampilkan No HP.** Menutup TV tidak menutup aplikasi; menutup aplikasi menutup TV.

## Khusus Debug (tidak ada di Release)

24. Pilihan waktu tahan **10 detik** di Pengaturan (untuk tes cepat) dan tombol "DEV: PC ... jadi kosong" di menu
    Antrean (logout paksa PC kelas itu yang sisa waktunya paling sedikit).
