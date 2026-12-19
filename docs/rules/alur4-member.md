# Alur 4 — Member & paket 100 jam (aturan untuk kode)

Sumber: brief dari project (PRD v1.8, FR-M0 sampai FR-M17), prototype disetujui Faiz 19 Des 2026.
File ini = aturan yang dipakai kode. PRD/TRD utama ada di project knowledge.

## Aturan (core + server)

1. **Member:** Username (disimpan huruf kecil, unik, regex `^[a-z0-9._]{3,20}$`), PasswordHash
   (PasswordHasher, password asli tidak pernah disimpan/di-log), MustChangePassword, CreatedAt, Status.
   Password minimal 4 karakter.
2. **Jam ada di HourBatch milik member:** kelas, menit sisa, tanggal hangus sendiri, sumber.
   Saldo per kelas = jumlah batch yang belum hangus dan sisa > 0. Jam tidak bisa pindah kelas.
   Pembelian baru TIDAK memperpanjang batch lama.
3. **Pakai yang paling cepat hangus dulu:** dalam sesi selalu potong dari batch yang hangus paling cepat
   (ticker Alur 3, 1 menit per 60 detik). Batch yang hangus di tengah sesi jadi 0 dengan catatan hangus
   (bukan pemasukan); sesi lanjut dengan batch lain, kalau habis → waktu habis + masa tenggang 30 detik.
4. **Login:** username tidak peka huruf besar/kecil. Salah → "Username atau password salah. (n/5)".
   5 kali salah di satu PC → login dikunci 60 detik (sama dengan login tiket).
   Akun sedang dipakai di PC lain → tolak: "Akun sedang dipakai di PC 01. Keluar dulu di sana."
   PC pertama tidak pernah ditendang. Satu sesi aktif per member, aman walau dua PC bersamaan.
5. **MustChangePassword = true** → setelah login tampil Ganti password (password baru 2x, min 4) sebelum saldo.
6. **Daftar dari PC:** hanya paket "boleh untuk daftar" (10 jam dan 100 jam) kelas PC ini, sekali bayar.
   Akun dibuat HANYA setelah bayar.
   - QRIS: lunas → buat member + batch + ledger Billing–QRIS → sesi mulai di PC itu.
     QRIS hangus/batal → tidak ada yang dibuat.
   - Tunai: pesanan tunai jenis MemberRegister, kode di PC, berlaku 15 menit. Username DIPESAN selama
     pesanan terbuka (orang lain tidak bisa pakai). Operator Terima → buat member + batch + ledger
     Billing–Tunai di shift yang buka → PC mulai sesi. Tolak/hangus → username dilepas, PC kembali ke
     form daftar dengan pesan.
7. **Member beli paket dari PC:** semua paket kelas PC ini termasuk 100 jam dan pilih-jam
   (PackagePricing). QRIS atau pesanan tunai jenis MemberBuy. Lunas → batch baru.
   Kalau member sedang main di PC ini, jam ditambahkan ke sesi yang jalan.
8. **Keluar:** sesi selesai, menit terpakai diambil dari batch (paling cepat hangus dulu), sisanya tetap di akun.
9. **Operator reset password:** buat password sementara 4 angka, set MustChangePassword, tampil SEKALI.
   AuditLog (operator, member, waktu) tanpa password.
10. **Operator jual paket ke member di kasir** (tunai atau QRIS, ledger di shift yang buka).
    Member baru di kasir: username + password diketik pelanggan, plus paket 10 jam atau 100 jam dalam satu bayar.
11. **Setting "Fitur member"** (default ON). OFF → server tolak login/daftar/beli member; layar PC sembunyikan
    kotak member; operator sembunyikan menu member. Tidak bisa dimatikan selama masih ada member dengan jam aktif.
    Akun dan jam tetap disimpan.

## Layar PC (agent, gaya gelap seperti Alur 3)

1. Layar kunci: dua kotak berdampingan. Kiri "MASUK MEMBER": username, password, MASUK, tombol
   "Daftar member" dan "Lupa password?". Kanan "MASUK TIKET TAMU". Di bawah: promo
   "PROMO · Paket 100 Jam Regular Rp600.000 · khusus member".
2. Lupa password → "Lupa password member? Minta operator reset di kasir."
3. Saldo "HALO, NANDA" + Keluar: saldo besar kelas PC ini ("65 j 20 m"), daftar "Paket aktif Regular"
   (nama, sisa, tanggal hangus), tag hijau "Dipakai duluan" di batch paling cepat hangus, catatan
   "Paket yang paling cepat hangus dipakai duluan.", catatan saldo kelas lain. Saldo 0 → peringatan
   "Saldo Regular kamu 0. Beli paket dulu…". Tombol MULAI MAIN (mati kalau 0) dan BELI PAKET.
4. Beli paket: chip "Member nanda · PC 03 Regular", kartu Pilih jam / 5 / 10 / 100 Jam, total,
   BAYAR QRIS / BAYAR TUNAI, kembali. Berhasil: "✓ Pembayaran berhasil. +10 Jam Regular masuk ke akunmu."
5. Daftar member: username, password, ulang password, kartu paket (5 Jam abu-abu "Tidak bisa untuk daftar",
   10 Jam, 100 Jam), catatan, total, BAYAR QRIS / BAYAR TUNAI. Error langsung di form.
6. Ganti password (aturan 5).
7. Widget sesi member: "SISA WAKTU", waktu, "nanda · PC 03", "+ Tambah Waktu", "Keluar".
   Setelah daftar: "🎉 Akun budi99 dibuat. Selamat main!"

## Aplikasi operator

1. Halaman "Member": cari, "+ Member baru", jumlah. Tabel: USERNAME (+ sejak, + tag "wajib ganti password"),
   saldo REGULAR / PREMIUM / VIP, HANGUS TERDEKAT, STATUS ("Main di PC 01"), tombol Detail, Reset password,
   Jual paket. Reset: banner hijau "Password sementara sari: 3178 · berikan ke pelanggan sekali saja…".
2. Dashboard: panel PC kosong punya tombol MEMBER → kotak member (cari, pilih, jual paket kelas ini, atau
   member baru).
3. Penjualan → tab "Member".
4. Pesanan Tunai: pesanan member "member: nanda · Beli 10 Jam (member)"; daftar diberi tag "MEMBER BARU".

## Data dev (hanya build Debug)

- nanda / 1234: Regular 10 Jam sisa 3j20m hangus 30 jam lagi; Regular 100 Jam sisa 62 jam hangus 18 hari lagi;
  Premium 5 Jam sisa 2 jam hangus 10 jam lagi.
- sari / 1234: Premium 100 Jam sisa 40 jam.
