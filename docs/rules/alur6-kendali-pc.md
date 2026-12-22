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
