# Alur 6 — Kendali PC (aturan dari brief kode, disetujui Faiz 22 Des 2026)

Dibangun bertahap: 6a server, 6b panel operator, 6c sisi PC (agent). Commit lokal per tahap, tes hijau.

## Aturan (PRD FR-R1–FR-R11)

1. **Riwayat**: setiap aksi jarak jauh dicatat per PC (operator, PC, aksi, waktu, alasan). Panel menampilkan
   "RIWAYAT PC INI" = 5 baris terakhir.
2. **Atur Waktu (gratis)**: tambah atau kurangi 15/30/60/120 menit. Alasan wajib: Kompensasi PC error / Promo /
   Salah input / Lainnya (+ catatan min 3 huruf).
   - Dicatat sebagai baris penjualan Rp0, jenis Gratis, cara bayar "Gratis", teks seperti
     "Waktu gratis +30 menit PC 07 · alasan". Tampil di Transaksi dengan tag "Rp0 · gratis",
     TIDAK bisa dibatalkan, TIDAK dihitung sebagai pemasukan billing.
   - Tambah > 30 menit perlu PIN owner (PIN salah dicatat + dihitung).
   - Kurangi >= sisa waktu ditolak ("pakai Logout paksa").
   - Member: waktu tambahan juga masuk jam member (batch kompensasi, hangus 24 jam).
   - PC Terkunci (waktu habis) lalu ditambah waktu → sesi lanjut.
3. **Kunci (jeda)**: layar pelanggan "PC DIKUNCI OPERATOR · waktu berhenti · sisa hh:mm:ss"; hitungan berhenti;
   tombol berganti "Buka kunci". Label kartu "Dijeda" (oranye).
4. **Logout paksa**: kotak konfirmasi; sesi berakhir sekarang. Sisa jam disimpan untuk member atau tiket;
   tamu tanpa tiket kehilangan waktu (kotak konfirmasi bilang begitu, merah).
5. **Restart**: kotak konfirmasi. PC dipakai: agent restart (FakeAgent/Sandbox: simulasi ~10–15 dtk), waktu berhenti
   selama restart, sesi lanjut otomatis saat agent tersambung lagi. Label kartu "Restart…". PC kosong: restart saja.
6. **Matikan**: kotak konfirmasi (bahaya). Dipakai: akhiri sesi seperti Logout paksa, lalu PC Offline
   ("Dimatikan operator").
7. **Pindah PC**: hanya ke PC kosong kelas SAMA, tidak ditahan antrean, bukan "Perlu dicek", bukan sedang restart.
   Alasan wajib: PC rusak / Permintaan pelanggan / Lainnya. Sisa waktu, member/tiket, dan pesanan makanan terbuka ikut
   pindah. Bisa walau PC asal Offline. Tidak ada PC kosong → peringatan + saran antrean (Alur 9). Dicatat di kedua PC.
8. Alasan "PC rusak" → PC lama ditandai **"Perlu dicek"**: layar pelanggan "PC SEDANG DICEK", login ditolak,
   tombol operator "Tandai OK" menghapusnya.
9. **Blokir aplikasi**: tombol Blokir per aplikasi yang jalan, dengan konfirmasi; berlaku untuk SEMUA PC, agent menutupnya
   di semua PC dan terus memblokir. Daftar blokir di panel dengan ✕ untuk membuka blokir. Disimpan di DB.
10. Semua aksi perlu shift terbuka + operator login. Hasil tampil sebagai toast dengan X.

## Agent

- Agent.Service menangani perintah SignalR baru (Jeda/Lanjut, Logout, Restart, Matikan, Tutup aplikasi / daftar blokir).
- Restart dan Matikan selalu **simulasi** (PC offline 12 dtk / 60 dtk lalu hidup lagi), juga di dalam Sandbox:
  restart/shutdown sungguhan di Windows Sandbox membuat Sandbox mati ("connection to the sandbox was lost").
  Restart/shutdown sungguhan untuk PC pelanggan asli dibuat bersama installer (Alur 11). FakeAgent: simulasi semua.

## Tetap berlaku

Tidak ada service/hardening/hook/policy di laptop Faiz (hanya di Sandbox). Jangan sentuh Tiket.txt, docs/PRD.md, docs/TRD.md.
Data contoh hanya di build Debug. Git lokal saja.

## Alur 6d — Nyalakan PC + sesi tunggu (disetujui Faiz 24 Des 2026: "Ya, dua-duanya")

11. **FR-R12 Nyalakan PC (Wake-on-LAN)**: panel PC Offline tanpa pelanggan punya tombol "NYALAKAN PC". Server mengirim
    magic packet WoL standar (UDP broadcast) ke MAC PC itu. Agent melaporkan MAC adaptor kabel saat tersambung; disimpan
    per PC di DB. MAC belum diketahui: bilang jelas PC harus tersambung sekali dulu. Label kartu "Menyala…" selama menunggu.
    PC tersambung → Kosong. Tidak ada jawaban (3 menit) → pesan merah "PC tidak merespons. Cek listrik, kabel LAN,
    atau Wake-on-LAN di BIOS".
12. **FR-R13 Sesi tunggu**: sesi tamu boleh dijual di PC Offline yang tanpa pelanggan, tanpa sesi tunggu, dan bukan
    "Perlu dicek" — dari panel (MULAI SESI TAMU) dan dari Penjualan → Mulai Sesi Langsung (daftar: "mati · dinyalakan").
    Setelah bayar: kirim WoL, kartu "Menunggu menyala", panel "Waktu belum jalan". Waktu TIDAK jalan. Saat agent tersambung,
    sesi mulai otomatis dan waktu mulai saat itu. MAC tidak diketahui / WoL gagal: sesi tetap mulai saat tombol power
    ditekan. Disimpan di DB (tahan restart aplikasi Operator). Satu sesi tunggu per PC. Masa berlaku paket tetap dihitung
    saat bayar.
13. **FR-R14 PC tidak menyala**: setelah 3 menit menunggu: peringatan merah di kartu dan panel. Aksi: "Nyalakan lagi";
    "Pindah ke PC lain" (PC kosong kelas sama, waktu mulai di sana; alasan PC rusak → PC lama Perlu dicek);
    "Batalkan & kembalikan uang" dengan konfirmasi. Dua aksi terakhir juga ada sebelum 3 menit. Batal = pembatalan dengan
    alasan "PC tidak menyala", TANPA PIN owner (pengecualian aturan Alur 5, hanya selama sesi belum pernah mulai); QRIS
    dikembalikan tunai seperti Alur 5. Kalau PC sudah tersambung sebelum konfirmasi: tolak "PC sudah menyala, sesi sudah
    mulai". Diatur di server: sesi tidak pernah bisa mulai DAN dikembalikan uangnya.
14. Tutup shift: sesi tunggu sudah dibayar → masuk pemasukan shift itu seperti biasa. Batal setelah shift penjualnya
    ditutup: **TIDAK BOLEH**, juga tidak dengan PIN owner (keputusan Faiz 24 Des 2026, "Tidak boleh"). Pelanggan menunggu:
    operator shift berikutnya tekan "Nyalakan lagi", atau "Pindah ke PC lain" saat ada PC kelas yang sama kosong.
    Pesan penolakan menjelaskan ini.
15. Semua langkah dicatat di RIWAYAT PC INI.
16. FakeAgent: simulasi WoL (PC kembali ~15 dtk setelah sinyal) + pilihan PC yang tidak pernah menjawab (uji 3 menit).
