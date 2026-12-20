# Alur 5 — Transaksi, Tutup Shift, Laporan + PIN owner (aturan untuk kode)

Sumber: brief dari project (PRD v1.10: FR-K1–K6, FR-K15, FR-K16, §8.14 FR-O1–O6), prototype disetujui Faiz 20 Des 2026.
PRD/TRD utama ada di project knowledge.

## PIN owner
1. PIN owner 6 angka, disimpan sebagai hash. Setup pertama = Alur 11. Sekarang: PIN dev 123456 hanya di build Debug.
2. Setiap buka kunci dan setiap PIN salah → AuditLog (operator yang jaga, apa, kapan; PIN tidak pernah dicatat).
   Tidak ada lockout. Jumlah PIN salah di shift tampil saat tutup shift dan di laporan shift.

## 5a Server / core
1. Baris transaksi tidak bisa diubah/dihapus. Tiap baris: no (T001), jam, sumber Billing/F&B, cara bayar Tunai/QRIS,
   jumlah, operator, shift, referensi (tiket / batch member / sesi PC / pesanan makanan).
2. **Batalkan (void, FR-K15):** alasan (Salah pilih paket / Salah kelas PC / Pelanggan batal / Lainnya + catatan min 3 huruf)
   + PIN owner. Hanya baris shift yang SEDANG BUKA. Penjualan jam hanya boleh dibatalkan kalau jamnya BELUM dipakai:
   tiket tidak sedang dipakai dan saldonya masih penuh; batch member belum tersentuh; jam tambahan di PC belum terpakai
   (boleh < 1 menit). Lalu jam itu dihapus (tiket tidak bisa dipakai: "Tiket ini sudah dibatalkan kasir", batch jadi 0,
   PC yang jalan berkurang jamnya). Kalau tidak boleh → tolak dengan alasan ("Tiket 190366 sedang dipakai di PC 08",
   "sudah dipakai, sisa 3 j 20 m dari 10 j").
   - Batal QRIS → baris kas tambahan "Uang kembali T013 (batal QRIS)": mengurangi kas seharusnya, BUKAN pemasukan.
   - Batal Tunai → baris itu tidak dihitung di kas dan pemasukan.
   - Baris "Uang kembali" tidak bisa dibatalkan. Pesanan makanan dari PC tidak bisa dibatalkan (Alur 8).
   - Baris asli tetap ada, ditandai dibatalkan (jam, operator, alasan).
3. **Angka per shift:** Billing–Tunai, Billing–QRIS, F&B–Tunai, F&B–QRIS, total (tidak termasuk yang dibatalkan dan
   uang kembali), jumlah transaksi, jumlah dibatalkan, kas masuk, kas keluar (uang kembali),
   kas seharusnya = kas awal + kas masuk − kas keluar (+ Tambah − Tarik nanti, Alur 7).
4. **Tutup shift (FR-K16):** diblok kalau masih ada pesanan tunai ("Masih ada 2 pesanan tunai… Terima atau tolak dulu").
   Pesanan makanan belum diantar = peringatan saja. Uang dihitung DIKUNCI dulu (blind count). Selisih ≠ 0 wajib catatan,
   tanpa PIN. Simpan dihitung, seharusnya, selisih, catatan atas nama operator. Laporan shift dicetak, operator keluar,
   PC tetap jalan. Kas awal shift berikutnya = uang dihitung ini.

## 5b Aplikasi operator
1. **Transaksi:** tab "Shift ini · Budi" dan "Hari ini (semua shift)" (yang kedua perlu PIN owner). Filter sumber, cara bayar,
   cari. Tabel terbaru di atas: JAM, NO, KETERANGAN, SUMBER, OPERATOR, JUMLAH, tombol "Batalkan". Baris batal dicoret +
   "Dibatalkan 02.37 · Budi · Salah pilih paket". Uang kembali: tag + jumlah merah negatif. Shift lama: "Shift sudah ditutup".
   Tampilkan jumlah baris + jumlah batal, TANPA total uang.
2. **Dialog batal:** detail, "Yang terjadi kalau dibatalkan", tombol alasan, catatan, PIN owner. Ditolak: kotak merah + Tutup.
3. **Tutup Shift:** peringatan (pesanan tunai = blok, PC masih dipakai, makanan belum diantar, PIN salah). Kiri "SHIFT INI"
   tanpa rincian pemasukan. Kanan "HITUNG UANG DI LACI": kas awal, "Kas seharusnya: tersembunyi", input, KUNCI HITUNGAN →
   baru tampil Tunai masuk, Uang kembali, Tarik/Tambah (Rp0 sampai Alur 7), Kas seharusnya, "✓ Pas" / "Kurang" / "Lebih",
   catatan kalau ≠ 0, TUTUP SHIFT & CETAK LAPORAN → konfirmasi → preview laporan (58 mm) → "Selesai → layar login".
4. **Gerbang owner:** Laporan, Data Awal, Pengaturan dan tab "Hari ini" → kotak "KHUSUS OWNER" + PIN + BUKA.
   Terbuka hanya halaman itu sampai pindah menu, Kunci layar, tutup shift, chip "Mode owner · mm:ss · Kunci", atau 5 menit.
   TIDAK ADA ikon gembok di sidebar/tab. Saklar "Fitur member" juga perlu PIN owner.
5. Sembunyikan total pemasukan dari operator (tidak ada total di Penjualan / Transaksi).

## 5c Laporan (owner) + Excel
Tab Harian, Per shift, Bulanan, Per paket & jam. Tombol Export Excel → .xlsx dengan sheet Ringkasan, Transaksi, Per Shift,
Per Paket, Jam, Pergerakan Kas (kosong sampai Alur 7), Ringkasan Bulanan. Simpan ke Documents\C3NeT\Laporan-yyyy-mm-dd.xlsx.
