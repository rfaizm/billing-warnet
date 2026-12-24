# Alur 7 — Tarik / Tambah Kas + ganti PIN owner (dari brief kode, disetujui Faiz 24 Des 2026)

1. Menu baru "Tarik / Tambah Kas" (tepat di atas Tutup Shift), untuk operator; perlu shift terbuka. Form: Tarik Kas atau
   Tambah Kas; jumlah > 0 dengan pemisah ribuan dan tombol cepat 50.000 / 100.000 / 200.000 / 500.000; alasan
   (Tarik: Setor ke owner, Setor ke bank, Lainnya; Tambah: Uang kembalian, Lainnya); "Lainnya" perlu catatan min 3 huruf;
   PIN owner (label di atas kolom, isi "6 angka"). Operator yang jaga disimpan sebagai Saksi dan tetap login.
2. Urutan cek: isian, lalu PIN, lalu jumlah. Tarik Kas lebih dari kas seharusnya ditolak TANPA menyebut angkanya:
   "Jumlah lebih besar dari uang yang seharusnya ada di laci. Tidak disimpan." Sama persis boleh. Cek + simpan satu langkah
   di server: klik dua kali / dua permintaan tidak bisa menyimpan dua kali atau membuat laci minus.
3. POP-UP BERHASIL (permintaan Faiz) setelah simpan: centang hijau, "TARIK KAS BERHASIL" / "TAMBAH KAS BERHASIL", jumlah,
   No, Jam, Alasan, Saksi, dan "Uang RpX sekarang diambil dari laci / masuk ke laci". Tombol "Cetak slip" dan "OK".
   Setelah batal: "TARIK KAS DIBATALKAN" / "TAMBAH KAS DIBATALKAN" dengan arah terbalik, tanpa tombol slip.
   Ditolak = pesan merah saja, tanpa pop-up. Tidak ada konfirmasi tambahan sebelum simpan (PIN owner = konfirmasi).
4. Daftar "CATATAN SHIFT INI": jam, jenis, alasan, saksi, jumlah, Cetak slip, Batalkan. Tidak pernah diubah / dihapus.
   Batal: alasan (Salah jumlah / Salah jenis / Tidak jadi / Lainnya + catatan) + PIN owner lagi; yang asli tetap, dicoret,
   "Dibatalkan". Batal Tambah Kas ditolak kalau kas seharusnya jadi minus.
5. Setelah "Kunci hitungan" di Tutup Shift: tidak ada pergerakan baru dan tidak ada batal di shift itu (dicek server).
   Shift tertutup: tidak ada batal.
6. Kas seharusnya = kas awal + pemasukan tunai − uang kembali + Tambah Kas − Tarik Kas (yang tidak batal). Baris terpisah
   "+ Tambah Kas" dan "− Tarik Kas" di Tutup Shift, HANYA setelah hitungan dikunci, plus daftar rinciannya.
   Bukan pemasukan dan bukan pengeluaran: tidak mengubah total pemasukan mana pun.
7. Laporan shift cetak: kedua baris, daftar PERGERAKAN KAS (termasuk yang batal), dan peringatan PIN. Laporan Harian:
   bagian PERGERAKAN KAS. Laporan Per shift: kolom Tarik / Tambah. Excel: sheet "Pergerakan Kas", gaya sama.
8. PIN salah dari mana pun dihitung di shift dan log. 5 kali atau lebih: peringatan merah di Tutup Shift, laporan shift,
   dan Laporan Per shift: "Ada N percobaan PIN owner yang salah di shift ini." Tidak dikunci. Di bawah 5: catatan kecil.
9. Pengaturan (di balik PIN owner): kartu GANTI PIN OWNER: PIN lama, PIN baru, Ulangi PIN baru. 6 angka, baru = ulangi,
   beda dari lama, tolak enam angka sama, 123456 dan 654321. PIN lama salah = dihitung gagal. Disimpan hash, langsung
   berlaku, PIN lama tidak berlaku lagi, dicatat di audit log tanpa PIN-nya. PIN contoh 123456 (Debug) hanya untuk DB
   baru; tidak menimpa PIN yang sudah diganti saat aplikasi dibuka lagi.
10. Slip (opsional): 58 mm seperti prototype (No, tanggal jam, alasan, jumlah, saksi, garis tanda tangan owner dan operator),
    lewat jalur cetak yang ada.

Migrasi EF harus tetap jalan untuk database tes yang sudah ada. Git lokal saja.
