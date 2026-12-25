# Alur 8 — POS F&B, Stok, Pesan Makanan dari PC (brief kode, prototype disetujui Faiz 24 Des 2026)

## Data
- Produk: nama (2–30 huruf, unik tanpa beda besar/kecil), foto, kategori (Makanan / Minuman / Snack), harga jual, harga modal,
  batas stok menipis (default 5), aktif. Tidak pernah dihapus.
- Pergerakan stok (append-only): waktu, produk, jumlah bertanda, jenis (Terjual / Stok masuk / Penyesuaian / Batal), catatan,
  operator, nomor pesanan.
- Pesanan makanan + item: salinan nama, jumlah, harga jual DAN harga modal saat jual. Nomor P001.. dari kasir, M001.. dari PC;
  unik, tidak dipakai ulang.
- Stok ditahan untuk QRIS yang terbuka: tersedia = stok − ditahan. Tahan dan jual dalam satu transaksi DB: dua pembeli tidak bisa
  mengambil barang terakhir. Setelah aplikasi dibuka lagi, tahanan dilepas / diselesaikan dengan benar (cek status bayar dulu).
- Foto: jpg/png/webp, cek isi file asli, maks ±5 MB, diperkecil, disimpan di folder samping database (ikut WARNET_DB),
  disajikan ke PC pelanggan dari Kestrel Operator. Nama file pengguna tidak pernah dipakai sebagai path. Tanpa foto = gambar netral.
- Produk contoh hanya di Debug (jual/modal, stok): Indomie Goreng Telur 12000/7000 20, Indomie Kuah Telur 12000/7000 15,
  Nasi Goreng 18000/10000 8, Roti Bakar Cokelat 10000/5500 10, Es Teh Manis 5000/1500 30, Kopi Susu 8000/3500 12,
  Es Jeruk 7000/2500 0, Air Mineral 4000/2200 24, Kentang Goreng 12000/6000 6, Chitato 8000/6000 2.

## POS F&B (operator, perlu shift terbuka)
- Menu foto, tab Semua / Makanan / Minuman / Snack, kotak cari. Habis = abu-abu "HABIS"; menipis = "Sisa n". Jumlah + / −;
  lebih dari tersedia ditolak: "Stok X tinggal n."
- Keranjang kanan: "Antar ke" (default "Ambil di kasir", atau PC yang dipakai), catatan maks 100, total, BAYAR, Kosongkan.
- Tunai: uang diterima, tombol cepat (Uang pas, 20rb, 50rb, 100rb), kembalian; kurang dari total ditolak. QRIS: stok ditahan
  selama QR terbuka; Batalkan / Ganti ke Tunai / kedaluwarsa melepas tahanan dan keranjang tetap. Tanpa QRIS → pesan jelas, pakai Tunai.
- Setelah bayar: pop-up "PEMBAYARAN BERHASIL" (total, kembalian, nomor, item, tujuan, peringatan stok menipis, "Cetak struk", OK).
- Pesanan ke PC → daftar Pesanan Makanan; "Ambil di kasir" → langsung selesai. Pemasukan ke F&B Tunai / F&B QRIS shift + operator
  yang buka; kas seharusnya termasuk F&B tunai.

## Pesanan Makanan
- Baru → Diproses → Diantar, badge di bar atas + suara untuk pesanan baru dari PC. Tampil nomor, PC, item, catatan, jam bayar, cara bayar.
- "Tidak bisa disajikan" + alasan (Stok habis / Barang rusak / Lainnya): uang kembali tunai, stok TIDAK kembali otomatis. Hanya sekali.
  **Tidak dihitung sebagai pemasukan** (keputusan Faiz 24 Des 2026, "Tidak dihitung"), seperti batal di Alur 5:
  - Dijual di shift yang masih buka: baris penjualan ditandai "Tidak disajikan" (tetap terlihat, tidak dihapus).
    Tunai 29.000 lalu tidak disajikan → laci bersih 0. QRIS 29.000 lalu tidak disajikan → baris "Uang kembali", laci −29.000.
  - Dijual di shift lalu yang sudah ditutup: shift itu tidak diubah (laporannya tetap). Shift yang buka dapat baris
    "F&B – Uang kembali (shift lalu)": laci −29.000 DAN pemasukan shift ini −29.000. Laporan harian / bulanan: penjualan tetap di
    hari jual, pengurangan di hari uang dikembalikan (kalau di hari yang sama, hasilnya 0).
  - Laba F&B tidak menghitung pesanan yang tidak disajikan.
- Cari by nomor pesanan atau nomor PC ("7", "07", "PC 7").

## Batal di Transaksi
- Pesanan kasir (P): aturan batal biasa (alasan, PIN owner, shift terbuka); stok kembali otomatis. Petunjuk: kalau makanan sudah
  dibuat, kurangi lagi lewat Sesuaikan (Rusak). Pesanan yang tidak bisa disajikan tidak bisa dibatalkan lagi. Pesanan PC (M) tidak
  bisa dibatalkan di sana → "Tidak bisa disajikan". Batal QRIS = uang kembali tunai seperti Alur 5. Pesanan P yang dibatalkan
  keluar dari daftar Pesanan Makanan aktif.

## Stok
- Tab Jumlah stok: stok, ditahan, status Aman / Menipis / Habis, daftar barang yang perlu dibeli, tombol "+ Stok masuk" dan
  "Sesuaikan". Badge menu = jumlah produk aktif yang menipis / habis.
- Stok masuk: tanpa harga, untuk semua (juga mode owner). Harga modal hanya diubah di Produk & harga (keputusan Faiz). Produk "Per kardus":
  pilihan "Hitung per: Kardus (isi N) | Buah" (awal: Kardus), "2 kardus x 40 = 80 buah", "20 -> 100 (+80)". Stok selalu disimpan dalam buah;
  catatan riwayat "2 kardus x 40" (isi kardus yang diubah nanti tidak mengubah riwayat lama). Operator hanya menerima isi kardus, bukan harga.
  Kolom lama "modal" di riwayat stok tetap ada supaya database lama tetap terbaca.
- Sesuaikan: isi jumlah NYATA, pratinjau "20 → 18 (−2)", alasan wajib (Rusak / Kedaluwarsa / Salah hitung / Dipakai sendiri /
  Lainnya + catatan min 3 huruf). Tanpa PIN owner; dicatat dengan nama operator. Angka sama ditolak; di bawah jumlah ditahan ditolak.
- Tab Riwayat stok: hanya baca.
- Tab Produk & harga: gerbang PIN owner. Tabel jual, modal, laba, batas; "+ Produk baru", "Ubah", "Nonaktifkan" (merah) /
  "Aktifkan" (hijau) dengan konfirmasi. Ditolak selama ditahan QRIS. Produk baru stok 0. Peringatan (tidak menolak) kalau modal ≥ jual.
- Harga modal "Per buah" | "Per kardus" di Ubah / Produk baru (keputusan Faiz, prototype). Per kardus: harga 1 kardus, isi (min 2), biaya tambahan
  per buah (boleh kosong). Modal = bulat ke atas(harga kardus / isi) + tambahan, dihitung di SERVER. Hasil langsung + "Untung" hijau / "Tidak untung"
  merah (peringatan, tidak menolak). Kembali ke Per buah: modal hasil hitung tetap, nilai kardus dihapus saat Simpan. Tabel: "📦 isi 40".
  Harga kardus dan biaya tambahan hanya untuk owner (seperti modal). Database lama: semua produk "Per buah".
  Cek owner juga di service.
- Cari di ketiga tab; Riwayat juga by nomor pesanan, alasan, operator.

## Laporan → tab "Laba F&B" (owner)
- Penjualan, modal, laba kotor, per produk, plus penyesuaian stok. Pakai modal saat jual. Tanpa pesanan batal / tidak disajikan.
  Ikut di Excel dengan gaya yang sama.

## PC pelanggan
- Tombol ketiga di widget "Pesan Makanan", hanya saat sesi aktif. Menu foto, tab, cari, keranjang, catatan, total. HANYA "BAYAR QRIS".
  QR kedaluwarsa seperti QRIS lain; bisa dibatalkan; waktu billing tetap jalan. Waktu habis saat QR makanan terbuka → tenggang
  berhenti seperti QRIS paket.
- Setelah bayar: "Pesanan diterima, akan diantar ke PC 07" + nomor; widget menampilkan status.
- Tanpa QRIS → tombol mati "QRIS tidak tersedia. Pesan makanan di kasir." Tanpa shift → "Kasir belum buka. Coba lagi nanti."
- Server yang menentukan harga, stok, nomor PC; harga modal tidak pernah dikirim ke PC. Notifikasi bayar berulang tidak membuat
  pesanan kedua / memotong stok dua kali. Bayar setelah tahanan habis: tidak hilang, dicatat dan ditunjukkan ke operator.

Aturan lama tetap: git lokal saja; jangan sentuh Tiket.txt, docs/PRD.md, docs/TRD.md; data contoh + PIN 123456 hanya Debug;
tidak ada kunci Midtrans di file / chat; tidak ada perubahan sistem di laptop.
