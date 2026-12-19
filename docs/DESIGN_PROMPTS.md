# Design Prompts — Billing Warnet C3NeT (FigCraft MCP)

These are ready-to-paste prompts. Each prompt makes **one screen** in FigCraft. No design system, no components, no setup.

## How to use (easy steps)
1. Open FigCraft and connect your AI chat to the FigCraft MCP.
2. Copy **one** prompt (the gray box) and paste it in the chat.
3. Wait until the screen is made. Then copy the next prompt.
4. If a screen is not good, say: *"Fix screen OP-03: make the PC cards bigger"* (change the text to what you want).

Tip: Make the screens in this order: **PC-01, OP-03, OP-06, PC-03, PC-04** first. These are the most important for the demo.

Every prompt already has the colors, fonts and style inside it, so you can paste them in any order.

**Prices used in all screens (C3NeT official price list):**
| Kelas | 1 Jam | 5 Jam | 10 Jam | 100 Jam |
|---|---|---|---|---|
| Regular | Rp8.000 | Rp35.000 | Rp65.000 | Rp600.000 |
| Premium | Rp10.000 | Rp45.000 | Rp85.000 | Rp800.000 |
| VIP | Rp14.000 | Rp65.000 | Rp125.000 | Rp1.200.000 |

Masa berlaku: 1 Jam = sampai tutup hari ini, 5 Jam = 24 jam, 10 Jam = 48 jam, 100 Jam = 30 hari (khusus member). Class tag colors (from the posters): Regular = blue, Premium = gold, VIP = purple `#A855F7`.

## Color & font summary (from the C3NeT logo)
| Use | Color |
|---|---|
| Background | `#0B0F1A` (dark navy) |
| Card | `#151C2E` with border `#24304A` |
| Blue (main) | `#1E90FF`, glow `#4FC3FF` |
| Gold / orange (accent) | `#FFC93C` → `#FF8A00` |
| Silver text | `#C9D1DC` |
| Green / Red | `#22C55E` / `#EF4444` |

Fonts: **Rajdhani Bold** (titles, timers, numbers) + **Inter** (normal text).

---

## Screen list
**A. Operator app (computer at the counter, 1440 x 900)**

- OP-01 Login Operator
- OP-02 Buka Shift
- OP-03 Dashboard PC
- OP-04 Detail PC (panel kendali)
- OP-05 Dialog Tambah/Kurangi Waktu dan Pindah PC
- OP-06 Penjualan Paket & Tiket Tamu
- OP-07 Dialog QRIS di Operator
- OP-08 Preview Tiket Tamu
- OP-09 Pesanan Tunai dari PC (Pending)
- OP-10 POS F&B
- OP-11 Stok & Produk
- OP-12 Antrean (Waiting List)
- OP-13 Layar Antrean untuk TV
- OP-14 Member
- OP-15 Transaksi (Buku Kas)
- OP-16 Tutup Shift
- OP-17 Laporan
- OP-18 Pengaturan
- OP-19 Pengaturan Printer & Backup
- OP-20 Layar Terkunci Operator (Idle) & Keluar
- OP-21 Dialog Tarik / Tambah Kas (PIN Owner)
- OP-22 Pengaturan PIN Owner
- OP-23 Data Awal — Pindahan Paket Lama
- OP-24 Data Awal — Pemasukan Lama per Bulan

**B. Customer PC lock screen (1920 x 1080)**
- PC-01 Layar Kunci Utama
- PC-02 Login Tiket Tamu
- PC-03 Beli Paket (Member)
- PC-04 Bayar QRIS di PC
- PC-05 Bayar Tunai — Kode Pesanan
- PC-06 Daftar Member
- PC-07 Member Masuk — Pilih/Saldo
- PC-08 Widget Sisa Waktu (saat main)
- PC-09 Waktu Habis — Masa Tenggang
- PC-10 Menghubungkan ke Server
- PC-11 PC Belum Terdaftar (Pairing)
- PC-12 Halaman Tambah Waktu (Tamu, saat main)

---

# A. Operator App

## OP-01 · Login Operator

```text
Create one desktop screen, 1440 x 900, named "OP-01 Login Operator".
LAYOUT: Center card 440px wide. Logo placeholder at the place shown: text logo "C3NeT" where "C" is chrome blue #1E90FF, "3" is gold #FFA515, "NeT" is silver #C9D1DC, small orange Wi-Fi icon above the "T", and a slanted dark banner below with "WARNET • E-SPORT • GAMING" in white with an orange underline. Logo on top of the card. Under it title "MASUK OPERATOR" and small text "Billing Warnet C3NeT".
Fields: "Username" (placeholder "contoh: budi"), "Password" (with eye icon to show/hide). Checkbox-free. Big primary button full width "MASUK". Under the button a small red error text example: "Username atau password salah".
Footer small muted text at bottom of screen: "Versi 1.0 · Server: Aktif" with green dot.
Background: dark with blue and gold soft glow behind the card.

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-02 · Buka Shift

```text
Create one desktop screen, 1440 x 900, named "OP-02 Buka Shift".
LAYOUT: Darkened background with a center modal card 480px wide.
Title "BUKA SHIFT". Text: "Halo, Budi! Masukkan uang kas awal di laci sebelum mulai."
Info rows: "Operator: Budi", "Waktu buka: Senin, 07 Des 2026 · 07:00".
Big money input "Kas awal" with "Rp" prefix, value "Rp200.000", large Rajdhani numbers.
Small muted note: "Shift sebelumnya ditutup oleh Andi · 06:58".
Buttons: primary full width "MULAI SHIFT".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-03 · Dashboard PC

```text
Create one desktop screen, 1440 x 900, named "OP-03 Dashboard PC".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Dashboard PC".
TOP SUMMARY: 5 small stat cards in a row: "Kosong 6" (green), "Dipakai 14" (blue), "Terkunci 2" (orange), "Offline 2" (red), "Pendapatan hari ini Rp1.245.000" (gold number).
FILTER ROW: chips "Semua", "Regular", "Premium", "VIP", and a search box "Cari PC atau nama...".
MAIN: grid of 24 PC cards (6 columns x 4 rows), each card 190 x 130px. Each card: big "PC 01" in Rajdhani, class tag ("Regular" blue tag, "Premium" gold tag or "VIP" purple #A855F7 tag), status pill colored by status, user line (e.g. "member: rizky_gg" or "Tamu · 482913"), remaining time big "01:24:10" for in-use cards, and a thin progress bar. Card top border 3px in the status color. Mix of statuses: most "Dipakai" (blue), some "Kosong" (green, show "Rp8.000/jam"), 2 "Terkunci" (orange, text "Waktu habis · 01:32 tersisa"), 2 "Offline" (red, gray content). One VIP card shows small gold label "Ditahan untuk antrean · 04:12".
Select PC 07 with a blue glow border. Show a small tooltip near the mouse over PC 07: "Klik untuk buka panel PC".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-04 · Detail PC (panel kendali)

```text
Create one desktop screen, 1440 x 900, named "OP-04 Detail PC".
Same as dashboard background: Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Dashboard PC".
Show the PC grid dimmed on the left, and a right side panel 420px wide (#151C2E, full height) for "PC 07".
PANEL CONTENT top to bottom:
- Header "PC 07" big, tag "Regular", status pill "Dipakai" blue, close X icon.
- User box: "Member: rizky_gg", "Mulai: 12:10", big remaining time "01:24:10" in gold Rajdhani, label "Sisa waktu".
- Section "Aplikasi aktif" with list rows (icon + name): "Valorant.exe", "Discord.exe", "Chrome.exe". Each row has a small red ghost button "Blokir".
- Section "JUAL PAKET (BAYAR)" with gold strip: big gold button "+ TAMBAH PAKET". Under it a small open dropdown preview showing packages for this PC's class: "1 Jam Rp8.000", "5 Jam Rp35.000", "10 Jam Rp65.000", "100 Jam Rp600.000" (tag "member"), and two small buttons "Tunai" / "QRIS".
- Section "ATUR WAKTU (GRATIS, WAJIB ALASAN)": buttons "+ Tambah waktu" (blue ghost) and "− Kurangi waktu" (ghost). Note: "Dicatat Rp0 dengan alasan".
- Section "Kendali": 2x2 grid of buttons with icons: "Kunci", "Logout paksa", "Restart", "Matikan" (Matikan in red outline).
- Button full width ghost "Pindah ke PC lain".
SECOND PANEL VARIANT (place it next to the first one, same size, for a free PC): header "PC 03", tag "Regular", status pill "Kosong" green. Section "MULAI DI PC INI": three big buttons stacked: gold "MULAI SESI TAMU" (subtext "Tanpa tiket · sisa jam tidak disimpan"), blue "JUAL TIKET UNTUK PC INI" (subtext "Tiket dicetak, kelas Regular"), ghost "MEMBER" (subtext "Cari member atau jual paket member"). Section "Kendali": buttons "Restart", "Matikan".


STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-05 · Dialog Tambah/Kurangi Waktu dan Pindah PC

```text
Create one desktop screen, 1440 x 900, named "OP-05 Dialog Waktu & Pindah".
Dark dimmed background. Show TWO modal cards side by side, each 460px wide.
MODAL 1 title "TAMBAH WAKTU · PC 07": toggle tabs "Tambah" (active blue) / "Kurangi". Quick chips "15 mnt", "30 mnt", "1 jam", "Lainnya". Input "Jumlah menit" value "30". Dropdown "Alasan" value "Kompensasi PC error" (options also: Promo, Salah input). Text area "Catatan (opsional)". Info box gold border: "Dicatat sebagai Rp0 dengan alasan." Buttons: ghost "Batal", primary "Simpan".
MODAL 2 title "PINDAH SESI · PC 07": text "Pilih PC tujuan (kelas Regular, status Kosong)". Grid of small PC chips: "PC 03", "PC 05", "PC 11", "PC 18" (green), one selected with blue glow. Dropdown "Alasan" value "PC rusak". Buttons: ghost "Batal", primary "Pindahkan".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-06 · Penjualan Paket & Tiket Tamu

```text
Create one desktop screen, 1440 x 900, named "OP-06 Penjualan".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Penjualan".
TABS at top: "Tiket Tamu" (active), "Member (Daftar / Top Up)", "Mulai Sesi Langsung".
LEFT (60%): Step "1. Pilih kelas PC": three big toggle cards "Regular · Rp8.000/jam" (selected, blue glow), "Premium · Rp10.000/jam" (gold border) and "VIP · Rp14.000/jam" (purple #A855F7 border). Step "2. Pilih paket": grid of 4 package cards (2 x 2), each with hours, price and a small validity line: "1 Jam Rp8.000 · s/d tutup hari ini", "5 Jam Rp35.000 · berlaku 24 jam", "10 Jam Rp65.000 · berlaku 48 jam" with gold "HEMAT" badge, and "100 Jam Rp600.000 · berlaku 30 hari" grayed out with tag "KHUSUS MEMBER" and hint "Pakai tab Member". One selected ("5 Jam").
RIGHT (40%): summary card "Ringkasan": rows "Kelas: Regular", "Paket: 5 Jam", "Berlaku sampai: 08 Des 2026 15:56", divider, big total "Rp35.000" gold. Section "Metode bayar": two big buttons "Tunai" (icon cash) and "QRIS" (icon QR). For Tunai show input "Uang diterima" "Rp50.000" and "Kembalian Rp15.000" in green. Primary button full width "BAYAR & CETAK TIKET".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-07 · Dialog QRIS di Operator

```text
Create one desktop screen, 1440 x 900, named "OP-07 QRIS Operator".
Dark dimmed background with center modal 520px wide.
Title "BAYAR DENGAN QRIS". Small text "Tunjukkan layar ini ke pelanggan".
White rounded box 300 x 300 with a sample QR code inside, "QRIS" logo text above the QR. Below: big amount "Rp35.000" gold, text "Tiket Tamu · Regular 5 Jam".
Countdown row: clock icon + "Berlaku 09:41" in orange, and a thin progress bar.
Status line with spinning loader: "Menunggu pembayaran..." (blue).
Small chip "MODE SANDBOX" gray-orange in the corner.
Buttons: ghost "Batalkan", ghost "Ganti ke Tunai".
Also show beside it a small success state card (300px): big green check circle, "PEMBAYARAN BERHASIL", "Rp35.000 · 14:35", primary button "Cetak Tiket".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-08 · Preview Tiket Tamu

```text
Create one desktop screen, 1440 x 900, named "OP-08 Preview Tiket".
Dark dimmed background, center modal 560px wide titled "TIKET BERHASIL DIBUAT".
Inside, a white paper ticket preview (58mm style, 280px wide, black monospace text "JetBrains Mono", dashed lines):
"C3NeT WARNET" bold center, "WARNET • E-SPORT • GAMING", dashed line, "KODE  : 482913" big bold, "PIN   : 7351" big bold, "Kelas : Regular", "Paket : 5 Jam", "Harga : Rp35.000", "Berlaku s/d: 08-12-2026 15:56", "Operator: Budi", dashed line, "Terima kasih, selamat bermain!".
Right of the paper: toggle "Lebar kertas: 58 mm / 80 mm", buttons primary "Cetak", ghost "Cetak Ulang", ghost "Tutup". Small muted text "Cetak ulang akan dicatat".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-09 · Pesanan Tunai dari PC (Pending)

```text
Create one desktop screen, 1440 x 900, named "OP-09 Pesanan Tunai".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Pesanan Tunai".
Info banner (blue border): "Pelanggan memesan dari PC dan bayar di kasir. Cocokkan kode, terima uang, lalu tekan Terima."
LIST of order cards (full width, stacked), each card: huge order code on the left in gold Rajdhani "4821", then "PC 07 · Regular", "Member: rizky_gg", "Paket: 10 Jam", big amount "Rp65.000", time left chip "Kedaluwarsa 08:12" (orange), and on the right buttons: green primary "TERIMA" and red ghost "Tolak".
Show 3 cards: "4821" (member top up), "1937" (Tamu tambah waktu, PC 12, 1 Jam Rp8.000), "5502" (Daftar member baru "dimas99", 10 Jam Rp65.000, with gold tag "MEMBER BARU").
Empty-state hint at bottom muted: "Pesanan yang kedaluwarsa otomatis hilang".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-10 · POS F&B

```text
Create one desktop screen, 1440 x 900, named "OP-10 POS F&B".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "POS F&B".
LEFT (65%): category chips: "Semua", "Mie", "Nasi", "Snack", "Minuman Dingin", "Kopi". Search box "Cari menu...". Photo grid 4 columns of product cards: square food photo placeholder (rounded top), name, price in gold, small stock text. Items: "Indomie Goreng Telur Rp10.000 · Stok 24", "Indomie Kuah Rp9.000", "Nasi Goreng Rp15.000", "Kopi Susu Rp6.000", "Es Teh Manis Rp4.000", "Pop Mie Rp7.000", "Kentang Goreng Rp10.000", "Air Mineral Rp4.000". One card "Teh Botol" is grayed out with red label "HABIS". One card shows orange label "Stok menipis · 3".
RIGHT (35%) cart panel "Pesanan": dropdown "Antar ke PC" value "PC 07". Cart rows with name, qty stepper (− 2 +), subtotal, trash icon: "Indomie Goreng Telur x2 Rp20.000", "Es Teh Manis x1 Rp4.000". Divider, big total "Rp24.000" gold. Payment buttons "Tunai" and "QRIS", input "Uang diterima Rp50.000", "Kembalian Rp26.000" green. Primary button "BAYAR".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-11 · Stok & Produk

```text
Create one desktop screen, 1440 x 900, named "OP-11 Stok".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Stok & Produk".
Top: alert card orange border: "3 produk stok menipis" with link "Lihat". Buttons on the right: gold "+ Stok Masuk", ghost "Penyesuaian", primary "+ Produk Baru".
TABS: "Produk" (active), "Riwayat Stok".
TABLE (dark rows, hover highlight): columns "Foto" (small thumb), "Nama", "Kategori", "Harga Jual", "Harga Modal", "Stok", "Batas Minimum", "Status", "Aksi". Rows: Indomie Goreng Telur / Mie / Rp10.000 / Rp6.500 / 24 / 10 / Aktif; Kopi Susu / Kopi / Rp6.000 / Rp3.000 / 3 (orange) / 10 / Aktif; Teh Botol / Minuman Dingin / Rp5.000 / Rp3.500 / 0 (red) / 6 / Aktif; Pop Mie / Mie / Rp7.000 / Rp4.500 / 15 / 5 / Nonaktif (gray). Aksi = edit and toggle icons.
RIGHT drawer open 400px: "STOK MASUK" form: dropdown "Produk" (Kopi Susu), "Jumlah" 24, "Harga modal per item" Rp3.000, "Tanggal" 07/12/2026, "Operator: Budi" (read only), primary "Simpan".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-12 · Antrean (Waiting List)

```text
Create one desktop screen, 1440 x 900, named "OP-12 Antrean".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Antrean".
Top right buttons: primary "+ Tambah Antrean", ghost "Tampilkan di TV".
Three columns side by side, one per PC class: "REGULAR" (blue header), "PREMIUM" (gold header) and "VIP" (purple #A855F7 header). Each column shows "3 menunggu".
Queue cards inside, numbered big "#1", "#2", "#3": name "Rizal", phone "0812-xxxx-1234" (optional), source chip "Walk-in" or "WhatsApp", waiting time "Menunggu 12 mnt".
In VIP column, card #1 is highlighted with gold glow and text "PC 21 DITAHAN · 04:12" countdown, buttons green "Sudah datang" and ghost "Lewati".
One card at the bottom of Regular column faded with red tag "Terlewat".
Also show a small modal in the corner "Tambah Antrean": fields "Nama", "No HP (opsional)", toggle "Kelas: Regular / Premium / VIP", toggle "Sumber: Walk-in / WhatsApp", primary "Simpan".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-13 · Layar Antrean untuk TV

```text
Create one TV screen, 1920 x 1080, named "OP-13 Antrean TV".
No sidebar. Full screen display for customers.
Top: Logo placeholder at the place shown: text logo "C3NeT" where "C" is chrome blue #1E90FF, "3" is gold #FFA515, "NeT" is silver #C9D1DC, small orange Wi-Fi icon above the "T", and a slanted dark banner below with "WARNET • E-SPORT • GAMING" in white with an orange underline. centered, under it big title "DAFTAR ANTREAN" and clock "14:32".
Three big panels side by side: "REGULAR" (blue), "PREMIUM" (gold) and "VIP" (purple). Each panel: "PC kosong: 0" counter, then list of queue rows with very big numbers and names: "#1 RIZAL", "#2 ANDRE", "#3 SITI". VIP panel row #1 glowing gold with text "SILAKAN KE PC 21 · 04:12".
Bottom running text bar (gold strip, slanted): "Paket 100 Jam Regular cuma Rp600.000 · Hemat Rp200.000 · Daftar member di layar PC!".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-14 · Member

```text
Create one desktop screen, 1440 x 900, named "OP-14 Member".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Member".
Top: search box "Cari username...", filter chips "Semua", "Aktif", "Saldo habis". Button primary "+ Top Up".
LEFT table (60%): columns "Username", "Terdaftar", "Saldo Regular", "Saldo Premium", "Saldo VIP", "Hangus terdekat", "Sesi", "Status". Rows: rizky_gg / 02 Des 2026 / 61 j 20 m / 0 j / 0 j / "08 Des 20:00" (orange) / "PC 07" blue chip / Aktif; dimas99 / 07 Des 2026 / 10 j 0 m / — / — / "09 Des 14:30" / — / Aktif; nadia.k / 07 Des 2026 / 0 j / 0 j / 41 j 10 m / "20 Des 18:00" / — / Aktif with small gray tag "PINDAHAN". Selected row rizky_gg.
RIGHT detail card (40%): avatar circle with initial, "rizky_gg". Section "PAKET AKTIF" (list of cards, soonest first): card 1 "5 Jam · Regular" sisa "3 j 20 m", "Hangus 08 Des 2026 20:00", small orange tag "Dipakai duluan"; card 2 "100 Jam · Regular" sisa "58 j 0 m" big blue, "Hangus 01 Jan 2027 14:10". Muted note: "Tiap paket punya tanggal hangus sendiri. Beli paket baru tidak memperpanjang paket lama." Section "Riwayat" list: "Beli 5 Jam Regular · Tunai · Rp35.000 · 07 Des", "Beli 100 Jam Regular · QRIS · Rp600.000 · 02 Des", "Sesi PC 07 · 2 j 25 m · 05 Des", "Hangus 1 j 15 m (10 Jam Regular) · 01 Des" in muted red. Buttons ghost "Reset password", primary "Jual Paket".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-15 · Transaksi (Buku Kas)

```text
Create one desktop screen, 1440 x 900, named "OP-15 Transaksi".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Transaksi".
Filter row: date range "07 Des 2026", dropdown "Sumber: Semua" (Billing QRIS, Billing Tunai, F&B QRIS, F&B Tunai), dropdown "Operator: Semua", dropdown "Shift: Pagi". Button gold "Tarik / Tambah Kas" (wallet icon), button ghost "Ekspor Excel".
Info chip muted: "Transaksi tidak bisa diubah atau dihapus. Gunakan Batalkan (void) dengan alasan."
TABLE columns: "Waktu", "Sumber" (colored chip: Billing QRIS blue, Billing Tunai green, F&B QRIS purple-blue, F&B Tunai gold), "Keterangan", "PC/Member", "Operator", "Jumlah", "Aksi".
Rows: 14:35 Billing Tunai "Tiket tamu Regular 5 jam" PC- Budi Rp35.000; 14:20 F&B QRIS "Indomie x2, Es teh" PC 07 Budi Rp24.000; 13:58 Billing QRIS "Paket 100 jam Regular" rizky_gg Budi Rp600.000; 13:40 Billing (gray chip "Gratis") "Kompensasi 30 mnt PC error" PC 12 Budi Rp0; 13:10 F&B Tunai row shown with strikethrough amount and red tag "DIBATALKAN · Salah input" plus linked void row below in red "-Rp10.000". Aksi: ghost red small button "Batalkan".
Below the table a second smaller card "PERGERAKAN KAS (bukan pendapatan)": rows 11:05 chip red-outline "Tarik Kas" "Setor ke owner · PIN owner ✓" saksi Budi "−Rp500.000"; 09:30 chip green-outline "Tambah Kas" "Uang kembalian · PIN owner ✓" saksi Budi "+Rp100.000". Aksi: ghost red small "Batalkan" (needs PIN owner).
Bottom sticky total bar: "Total pendapatan hari ini Rp1.245.000" gold (muted note next to it: "Tarik/Tambah Kas tidak dihitung sebagai pendapatan").

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-16 · Tutup Shift

```text
Create one desktop screen, 1440 x 900, named "OP-16 Tutup Shift".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Tutup Shift".
LEFT card "Ringkasan Shift Pagi · Budi · 07:00 – 15:00": rows "Kas awal Rp200.000", "Billing Tunai +Rp620.000", "F&B Tunai +Rp185.000", "Tambah Kas (owner) +Rp100.000" in green, "Tarik Kas (owner) −Rp500.000" in red, divider, bold "Kas seharusnya Rp605.000". Under the Tarik/Tambah rows a small expandable list "Rincian pergerakan kas": "11:05 Tarik Kas · Setor ke owner · saksi Budi · Rp500.000", "09:30 Tambah Kas · Uang kembalian · saksi Budi · Rp100.000". Below muted rows (not cash): "Billing QRIS Rp390.000", "F&B QRIS Rp50.000", "Jam gratis 1 j 30 m". Small ghost button "Tarik / Tambah Kas" at the card bottom.
Orange warning banner above both cards (shown only when it happens): warning icon, "Ada 5 percobaan PIN owner yang salah di shift ini."
RIGHT card: title "HITUNG UANG DI LACI". Big money input "Uang dihitung" value "Rp595.000". Result box red border: "Selisih: −Rp10.000 (KURANG)" in red big text (also show small variant hint text "Lebih" in green for reference). Text area "Catatan (opsional)". Warning text orange: "Setelah ditutup, kamu akan otomatis keluar."
Buttons: ghost "Batal", gold "TUTUP SHIFT & CETAK LAPORAN".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-17 · Laporan

```text
Create one desktop screen, 1440 x 900, named "OP-17 Laporan".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Laporan".
Top: tabs "Harian" (active), "Per Shift", "Bulanan", "Per Paket". Date picker "07 Des 2026". Button ghost "Ekspor Excel".
Row of 4 stat cards: "Total Pendapatan Rp1.245.000" (gold), "Billing Rp1.010.000", "F&B Rp235.000", "Laba Kotor F&B Rp98.000".
Middle: left a bar chart "Pendapatan per jam" (bars blue #1E90FF, highlight bar gold); right a donut chart "Per sumber" with 4 parts: Billing QRIS (blue), Billing Tunai (green), F&B QRIS (light blue), F&B Tunai (gold), with legend.
Small extra card on the right edge, title "Bulanan (preview)": a mini bar chart of 4 months "Sep", "Okt", "Nov" (gray striped bars, legend "Data lama (input manual)") and "Des" (blue bar, legend "Dari sistem").
Bottom: left card "Jam" with 4 numbers: "Terjual 86 j", "Dipakai 71 j", "Hangus 4 j", "Pindahan 120 j" (muted gray, small note "jam dari paket lama, bukan pendapatan"). Right table "Per Operator": Budi Rp845.000 selisih −Rp10.000 (red); Andi Rp400.000 selisih Rp0 (green).

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-18 · Pengaturan

```text
Create one desktop screen, 1440 x 900, named "OP-18 Pengaturan".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Pengaturan".
Left inner menu (220px): "PC & Pairing", "Kelas & Tarif", "Paket", "Member & Waktu", "Printer", "Banner Promo", "Operator", "PIN Owner", "Backup", "Tentang". Active: "Kelas & Tarif".
Content area cards:
Card 1 "Kelas PC": table rows "Regular Rp8.000/jam 12 PC" (blue tag), "Premium Rp10.000/jam 8 PC" (gold tag), "VIP Rp14.000/jam 4 PC" (purple tag), edit icons, button "+ Kelas".
Card 2 "Paket": class chips "Regular" (active), "Premium", "VIP". Table columns "Paket", "Harga", "Masa berlaku", "Khusus member", "Boleh untuk daftar", "Aktif". Rows: "1 Jam / Rp8.000 / Sampai tutup hari ini / — / — / on"; "5 Jam / Rp35.000 / 24 jam / — / — / on"; "10 Jam / Rp65.000 / 48 jam / — / ✓ / on"; "100 Jam / Rp600.000 / 30 hari / ✓ / ✓ / on". Edit icons, button "+ Paket". Muted note: "Harga awal sesuai daftar harga resmi C3NeT."
Card 3 "Aturan Member & Waktu": switch "Fitur member: AKTIF" (green) with muted note "Tidak bisa dimatikan selama masih ada member yang punya sisa jam", chips "Paket untuk daftar member: 10 Jam, 100 Jam", time input "Jam tutup / akhir hari: 23:59", date "Tanggal mulai pakai sistem: 07 Des 2026", number inputs "Peringatan waktu (menit): 10, 5, 1", "Masa tenggang (menit): 2", "Waktu tahan antrean (menit): 5".
Card 4 small "PC menunggu pairing": "Kode 482913 · IP 192.168.1.27" with input "Nomor PC" "PC 25", dropdown "Kelas" Regular, primary "Daftarkan".
Bottom right primary "Simpan Perubahan".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-19 · Pengaturan Printer & Backup

```text
Create one desktop screen, 1440 x 900, named "OP-19 Printer & Backup".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Pengaturan".
Left inner menu same as settings ("PC & Pairing", "Kelas & Tarif", "Paket", "Member & Waktu", "Printer", "Banner Promo", "Operator", "Backup", "Tentang") with "Printer" active.
Card "Printer Tiket": toggle "Koneksi: USB / LAN" (LAN active), input "Alamat IP" "192.168.1.50", input "Port" "9100", toggle "Lebar kertas: 58 mm / 80 mm", status chip green "Terhubung", buttons ghost "Cetak Halaman Tes", primary "Simpan".
Card "Backup Database": text "Backup terakhir: Hari ini 03:00" with green check, path "D:\WarnetBackup", primary "Backup Sekarang". Example warning banner orange on top: "Backup terakhir lebih dari 26 jam lalu!".
Card "Banner Promo": image upload area dashed border "Seret gambar ke sini" with preview thumbnail, input "Teks promo".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-20 · Layar Terkunci Operator (Idle) & Keluar

```text
Create one desktop screen, 1440 x 900, named "OP-20 Idle Lock".
Blurred dark dashboard behind. Center card 420px: lock icon in blue glow, title "LAYAR TERKUNCI", text "Tidak ada aktivitas 10 menit. Masukkan password untuk lanjut.", "Operator: Budi", password input, primary "BUKA". Small link "Ganti operator".
Next to it a second smaller modal (red top border) titled "Keluar dari aplikasi?": warning icon, text "Semua PC akan terkunci.", password input, buttons ghost "Batal", red "Keluar".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

---

## OP-21 · Dialog Tarik / Tambah Kas (PIN Owner)

```text
Create one desktop screen, 1440 x 900, named "OP-21 Dialog Tarik Tambah Kas".
Dark dimmed background (Transaksi page blurred behind). Show TWO modal cards side by side, each 480px wide.
MODAL 1 title "TARIK / TAMBAH KAS": toggle tabs "Tarik Kas" (active, red-orange) / "Tambah Kas". Info line muted: "Uang di laci seharusnya: Rp1.105.000". Big money input "Jumlah" value "Rp500.000". Dropdown "Alasan" value "Setor ke owner" (options also: Setor ke bank, Lainnya). Text area "Catatan" (placeholder "Wajib diisi jika pilih Lainnya"). Divider. Section "PIN OWNER": 6 round PIN dots (input masked), small text "Hanya owner yang tahu PIN ini." Row muted: "Saksi: Budi (Shift Pagi) · 11:05". Info box blue border: "Ini bukan pengeluaran. Uang pindah ke owner dan tidak mengurangi pendapatan." Buttons: ghost "Batal", gold "SIMPAN & CETAK BUKTI".
MODAL 2 (error state of same dialog, smaller, red top border) title "PIN SALAH": text "PIN owner tidak cocok. Coba lagi.", muted "Percobaan salah dicatat di log.", 6 PIN dots with red outline, buttons ghost "Batal", primary "Coba Lagi".
Below the modals a small preview of a 58 mm thermal slip: "BUKTI TARIK KAS", "07 Des 2026 11:05", "Jumlah: Rp500.000", "Alasan: Setor ke owner", "Saksi: Budi", "Disetujui: PIN owner".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-22 · Pengaturan PIN Owner

```text
Create one desktop screen, 1440 x 900, named "OP-22 Pengaturan PIN Owner".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Pengaturan".
Left inner menu (220px): "PC & Pairing", "Kelas & Tarif", "Paket", "Member & Waktu", "Printer", "Banner Promo", "Operator", "PIN Owner", "Backup", "Tentang". Active: "PIN Owner".
Content card 560px "GANTI PIN OWNER": text "PIN owner dipakai untuk Tarik Kas, Tambah Kas, dan membatalkannya." Three masked 6-digit PIN inputs: "PIN lama", "PIN baru", "Ulangi PIN baru". Muted note: "PIN disimpan teracak (tidak bisa dilihat siapa pun). Lupa PIN? Hubungi developer." Button primary "Simpan PIN Baru".
Second card "Percobaan PIN salah (7 hari terakhir)": small table "07 Des 10:58 · Budi · Shift Pagi", "07 Des 10:59 · Budi · Shift Pagi", "05 Des 21:14 · Andi · Shift Malam". Muted note: "Tidak ada penguncian. Peringatan muncul di laporan shift jika salah 5 kali atau lebih."

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-23 · Data Awal — Pindahan Paket Lama

```text
Create one desktop screen, 1440 x 900, named "OP-23 Pindahan Paket".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Pengaturan".
Page title "Data Awal". Active sidebar item "Data Awal". Tabs at top: "Pindahan Paket" (active), "Pemasukan Lama".
Info banner (blue border): "Untuk pelanggan yang sudah beli paket sebelum sistem ini dipakai. Sisa jam masuk ke akun member baru. Tidak dihitung sebagai pendapatan hari ini."
LEFT card (40%) "TAMBAH MANUAL": inputs "Nama pelanggan" (Rizal), "Username" (rizal_c3, helper "Kosongkan untuk dibuat otomatis"), "No HP (opsional)", toggle "Kelas: Regular / Premium / VIP" (Regular active), dropdown "Paket" (100 Jam), "Sisa jam" two small inputs "63" jam "30" menit, date "Tanggal beli" 20/11/2026, read-only result row "Hangus: 20 Des 2026" in gold. Primary button "SIMPAN (PIN OWNER)".
RIGHT card (60%) "UPLOAD EXCEL": dashed drop zone with Excel icon "Tarik file .xlsx ke sini atau klik untuk pilih", ghost button "Unduh Template Excel". Under it "PRATINJAU · paket_lama.xlsx": table columns "Nama", "Username", "Kelas", "Paket", "Sisa Jam", "Tanggal Beli", "Hangus", "Status". Rows: Rizal / rizal_c3 / Regular / 100 Jam / 63:30 / 20/11/2026 / 20 Des 2026 / green "OK"; Andre / andre99 / VIP / 100 Jam / 41:10 / 25/11/2026 / 25 Des 2026 / green "OK"; Siti / (otomatis) / Premium / 100 Jam / 12:00 / 01/11/2026 / 01 Des 2026 / red "Sudah hangus"; Budi S / rizal_c3 / Regular / 100 Jam / 80:00 / 02/12/2026 / 01 Jan 2027 / red "Username sudah dipakai". Summary line: "2 baris OK · 2 baris error (tidak akan disimpan)". Primary button "SIMPAN 2 BARIS (PIN OWNER)".
Bottom card "Riwayat Pindahan": rows "07 Des 16:10 · nadia.k · VIP · 41 j 10 m · hangus 20 Des · oleh Budi", with ghost red small button "Batalkan".
Small modal preview at bottom right (380px) "AKUN DIBUAT": "Username: rizal_c3", "Password sementara: 482 913", note "Tampil sekali saja. Cetak atau catat sekarang.", buttons primary "Cetak Slip", ghost "Tutup".

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## OP-24 · Data Awal — Pemasukan Lama per Bulan

```text
Create one desktop screen, 1440 x 900, named "OP-24 Pemasukan Lama".
Left sidebar 240px wide (#0F1526): logo at top (small), then menu items with icons: Dashboard PC, Penjualan, Pesanan Tunai, POS F&B, Stok, Antrean, Member, Transaksi, Laporan, Data Awal, Tutup Shift, Pengaturan. Active item has a blue left bar and blue glow background. At the bottom: operator name "Budi", label "Shift Pagi · dibuka 07:00", and a "Keluar" ghost button. Top bar 64px: page title on the left, on the right a clock "Senin, 07 Des 2026 · 14:32", internet status chip "Internet: Online" (green dot), and a bell icon with orange badge "2" for pending cash orders. Page title "Pengaturan".
Page title "Data Awal". Active sidebar item "Data Awal". Tabs at top: "Pindahan Paket", "Pemasukan Lama" (active).
Info banner (gold border): "Isi total pemasukan per bulan sebelum sistem dipakai (07 Des 2026). Hanya untuk perbandingan di laporan bulanan. Tidak masuk kas shift."
LEFT card (40%) "TAMBAH / UBAH": month picker "Bulan" (Nov 2026), toggle "Sumber: Billing / F&B / Lainnya" (Billing active), money input "Jumlah" Rp15.400.000, text area "Catatan (opsional)" ("Dari buku catatan owner"). Primary button "SIMPAN (PIN OWNER)". Muted note: "Bulan Desember 2026 = pemasukan tanggal 1–6 Des saja."
RIGHT card (60%) "DATA LAMA": table columns "Bulan", "Billing", "F&B", "Lainnya", "Total", "Aksi". Rows: Sep 2026 / Rp13.200.000 / Rp2.900.000 / — / Rp16.100.000; Okt 2026 / Rp14.800.000 / Rp3.100.000 / Rp250.000 / Rp18.150.000; Nov 2026 / Rp15.400.000 / Rp3.350.000 / — / Rp18.750.000; Des 2026 (1–6) / Rp2.900.000 / Rp640.000 / — / Rp3.540.000. Edit icon in "Aksi" (needs PIN owner). Small gray tag on every row "Data lama".
Under the table a bar chart "Perbandingan Bulanan": Sep, Okt, Nov in gray striped bars (legend "Data lama (input manual)"), Des in blue bar split: striped gray part "1–6 Des data lama" + solid blue part "7 Des – sekarang dari sistem".
Muted footer text: "Setiap perubahan tersimpan di log (nilai lama dan baru)."

STYLE (use exactly): Dark gaming e-sport look based on the "C3NeT" warnet logo. Background #0B0F1A, sidebar #0F1526, cards #151C2E with 1px border #24304A and 12px corner radius. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange #FFA515 (gradient #FFC93C to #FF8A00), silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3. Status colors: green #22C55E (free/success), blue #1E90FF (in use), orange #FFA515 (warning/locked), red #EF4444 (offline/danger), gray #4B5563 (off). Font: "Rajdhani" Bold for headings and big numbers (uppercase, slightly wide), "Inter" Regular/Medium for body text. Buttons: primary = blue gradient #1E90FF to #4FC3FF with soft blue glow; secondary = gold gradient #FFC93C to #FF8A00 with dark text #0B0F1A; ghost = transparent with #24304A border. Thin angled (slanted 10°) accent strips in gold under section titles, like the logo's banner. Use simple line icons. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

---

# B. Customer PC (Lock Screen)

## PC-01 · Layar Kunci Utama

```text
Create one full-screen PC lock screen, 1920 x 1080, named "PC-01 Layar Kunci".
TOP LEFT: chip "PC 07 · Regular · Rp8.000/jam" (silver text, blue left border). TOP RIGHT: clock "14:32" big Rajdhani and date "Senin, 07 Des 2026".
CENTER LEFT (55%): Logo placeholder at the place shown: text logo "C3NeT" where "C" is chrome blue #1E90FF, "3" is gold #FFA515, "NeT" is silver #C9D1DC, small orange Wi-Fi icon above the "T", and a slanted dark banner below with "WARNET • E-SPORT • GAMING" in white with an orange underline. Large logo. Under it a promo banner card 16:9 (image placeholder of gamers) with gold strip text "PAKET 100 JAM CUMA Rp600.000 · HEMAT Rp200.000".
CENTER RIGHT: login card 520px wide with 2 tabs: "MEMBER" (active, blue underline) and "TIKET TAMU".
Member tab: inputs "Username", "Password" (eye icon), primary big button "MASUK".
Divider with text "atau".
Two buttons: gold "DAFTAR MEMBER" and ghost "BELI PAKET (khusus member)".
Small muted text under card: "Tamu? Beli tiket di kasir." Add a small side note on the canvas (outside the screen): "Jika fitur member dimatikan, tab MEMBER, DAFTAR MEMBER dan BELI PAKET disembunyikan; hanya TIKET TAMU yang tampil."
BOTTOM: thin footer "C3NeT · WARNET • E-SPORT • GAMING".

STYLE (use exactly): Full-screen dark gaming e-sport look based on the "C3NeT" warnet logo (blue "C", gold "3", silver chrome "NeT", orange Wi-Fi symbol, tagline "WARNET • E-SPORT • GAMING"). Background: deep navy #0B0F1A with a soft radial blue glow #1E90FF at 15% opacity in the top-left and gold glow #FF8A00 at 10% in the bottom-right, plus faint diagonal tech lines. Panels: glass cards #151C2E at 85% opacity, 1px border #24304A, 16px corner radius, soft shadow. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange gradient #FFC93C to #FF8A00, silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3, red #EF4444 for errors, green #22C55E for success. Font: "Rajdhani" Bold for headings, timers and big numbers (uppercase), "Inter" for body text. Big touch-friendly inputs (56px tall, dark fill #0F1526, blue focus border). Primary button = blue gradient with glow; secondary button = gold gradient with dark text #0B0F1A. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## PC-02 · Login Tiket Tamu

```text
Create one full-screen PC lock screen, 1920 x 1080, named "PC-02 Login Tiket".
Same layout as main lock screen: chip "PC 07 · Regular · Rp8.000/jam" top left, clock top right, Logo placeholder at the place shown: text logo "C3NeT" where "C" is chrome blue #1E90FF, "3" is gold #FFA515, "NeT" is silver #C9D1DC, small orange Wi-Fi icon above the "T", and a slanted dark banner below with "WARNET • E-SPORT • GAMING" in white with an orange underline. on the left.
Right login card with tab "TIKET TAMU" active.
Input "Kode Tiket" shown as 6 separate boxes (like OTP) with digits "4 8 2 9 1 3". Input "PIN" as 4 boxes with dots. Big primary button "MASUK".
Help text: "Kode dan PIN ada di tiket dari kasir. Masa berlaku tertulis di tiket."
Error example in red under PIN: "Tiket ini untuk kelas VIP. Silakan pakai PC VIP."
Big on-screen number keypad (3x4, 0-9, hapus, OK) under the card for mouse use.

STYLE (use exactly): Full-screen dark gaming e-sport look based on the "C3NeT" warnet logo (blue "C", gold "3", silver chrome "NeT", orange Wi-Fi symbol, tagline "WARNET • E-SPORT • GAMING"). Background: deep navy #0B0F1A with a soft radial blue glow #1E90FF at 15% opacity in the top-left and gold glow #FF8A00 at 10% in the bottom-right, plus faint diagonal tech lines. Panels: glass cards #151C2E at 85% opacity, 1px border #24304A, 16px corner radius, soft shadow. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange gradient #FFC93C to #FF8A00, silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3, red #EF4444 for errors, green #22C55E for success. Font: "Rajdhani" Bold for headings, timers and big numbers (uppercase), "Inter" for body text. Big touch-friendly inputs (56px tall, dark fill #0F1526, blue focus border). Primary button = blue gradient with glow; secondary button = gold gradient with dark text #0B0F1A. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## PC-03 · Beli Paket (Member)

```text
Create one full-screen PC screen, 1920 x 1080, named "PC-03 Beli Paket".
Top bar: back arrow "Kembali", title "BELI PAKET", chip "PC 07 · Regular". Right: user chip "rizky_gg" with avatar.
Info card at top: "Saldo Regular kamu: 3 j 20 m" and orange text "hangus 08 Des 20:00".
Package grid (4 columns, big cards 360 x 220): "1 JAM Rp8.000" (line "s/d tutup hari ini"), "5 JAM Rp35.000" (line "berlaku 24 jam"), "10 JAM Rp65.000" (line "berlaku 48 jam", gold border, badge "TERLARIS"), "100 JAM Rp600.000" (line "berlaku 30 hari", badge "HEMAT Rp200.000"). Package hours in huge Rajdhani, price in gold. Selected card "10 JAM" with blue glow and check, and under it "Berlaku sampai 09 Des 2026 14:32".
Bottom bar sticky: "Total Rp65.000" big gold on left; right two big buttons: primary "BAYAR QRIS" (QR icon) and gold "BAYAR TUNAI" (cash icon).
Small note: "Paket hanya untuk PC Regular. Masa berlaku dihitung dari jam beli dan tidak memperpanjang paket lain. Sisa jam tidak bisa diuangkan." 

STYLE (use exactly): Full-screen dark gaming e-sport look based on the "C3NeT" warnet logo (blue "C", gold "3", silver chrome "NeT", orange Wi-Fi symbol, tagline "WARNET • E-SPORT • GAMING"). Background: deep navy #0B0F1A with a soft radial blue glow #1E90FF at 15% opacity in the top-left and gold glow #FF8A00 at 10% in the bottom-right, plus faint diagonal tech lines. Panels: glass cards #151C2E at 85% opacity, 1px border #24304A, 16px corner radius, soft shadow. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange gradient #FFC93C to #FF8A00, silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3, red #EF4444 for errors, green #22C55E for success. Font: "Rajdhani" Bold for headings, timers and big numbers (uppercase), "Inter" for body text. Big touch-friendly inputs (56px tall, dark fill #0F1526, blue focus border). Primary button = blue gradient with glow; secondary button = gold gradient with dark text #0B0F1A. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## PC-04 · Bayar QRIS di PC

```text
Create one full-screen PC screen, 1920 x 1080, named "PC-04 Bayar QRIS".
Center glass card 720px wide.
Title "SCAN UNTUK BAYAR". Subtitle "Pakai aplikasi e-wallet atau m-banking apa saja".
White rounded box 420 x 420 with QR code inside and "QRIS" label on top.
Under it: "Paket 10 Jam · Regular" and huge amount "Rp65.000" in gold.
Countdown pill orange: "Berlaku 09:41". Status with loader: "Menunggu pembayaran..." in blue.
Small row of e-wallet name chips (text only): "GoPay", "OVO", "DANA", "ShopeePay", "m-Banking".
Bottom buttons: ghost "Batal", ghost "Ganti ke Bayar Tunai".
Right side small success state card (400px): big green check with glow, "PEMBAYARAN BERHASIL", "10 jam Regular ditambahkan · berlaku s/d 09 Des 14:32", text "PC terbuka dalam 3..." 

STYLE (use exactly): Full-screen dark gaming e-sport look based on the "C3NeT" warnet logo (blue "C", gold "3", silver chrome "NeT", orange Wi-Fi symbol, tagline "WARNET • E-SPORT • GAMING"). Background: deep navy #0B0F1A with a soft radial blue glow #1E90FF at 15% opacity in the top-left and gold glow #FF8A00 at 10% in the bottom-right, plus faint diagonal tech lines. Panels: glass cards #151C2E at 85% opacity, 1px border #24304A, 16px corner radius, soft shadow. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange gradient #FFC93C to #FF8A00, silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3, red #EF4444 for errors, green #22C55E for success. Font: "Rajdhani" Bold for headings, timers and big numbers (uppercase), "Inter" for body text. Big touch-friendly inputs (56px tall, dark fill #0F1526, blue focus border). Primary button = blue gradient with glow; secondary button = gold gradient with dark text #0B0F1A. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## PC-05 · Bayar Tunai — Kode Pesanan

```text
Create one full-screen PC screen, 1920 x 1080, named "PC-05 Bayar Tunai".
Center glass card 720px.
Title "BAYAR DI KASIR". Text: "Sebutkan kode ini ke operator dan bayar tunai."
Huge order code in 4 separate big boxes with gold gradient numbers: "4 8 2 1" (each box 120px, Rajdhani 96px).
Details: "Paket 10 Jam · Regular", amount "Rp65.000" gold, "PC 07".
Countdown: "Kode berlaku 14:59" orange with progress bar.
Status with loader: "Menunggu konfirmasi operator..."
Illustration hint: small icon of a person walking to a counter.
Buttons: ghost "Batalkan Pesanan", ghost "Ganti ke QRIS".

STYLE (use exactly): Full-screen dark gaming e-sport look based on the "C3NeT" warnet logo (blue "C", gold "3", silver chrome "NeT", orange Wi-Fi symbol, tagline "WARNET • E-SPORT • GAMING"). Background: deep navy #0B0F1A with a soft radial blue glow #1E90FF at 15% opacity in the top-left and gold glow #FF8A00 at 10% in the bottom-right, plus faint diagonal tech lines. Panels: glass cards #151C2E at 85% opacity, 1px border #24304A, 16px corner radius, soft shadow. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange gradient #FFC93C to #FF8A00, silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3, red #EF4444 for errors, green #22C55E for success. Font: "Rajdhani" Bold for headings, timers and big numbers (uppercase), "Inter" for body text. Big touch-friendly inputs (56px tall, dark fill #0F1526, blue focus border). Primary button = blue gradient with glow; secondary button = gold gradient with dark text #0B0F1A. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## PC-06 · Daftar Member

```text
Create one full-screen PC screen, 1920 x 1080, named "PC-06 Daftar Member".
Top bar: back arrow "Kembali", title "DAFTAR MEMBER", chip "PC 07 · Regular".
Stepper at top: "1 Akun" (active) — "2 Pilih Paket" — "3 Bayar".
LEFT card (form): inputs "Username" (helper "Huruf kecil dan angka, tanpa spasi"), "Password", "Ulangi Password". Success check green next to username "Username tersedia".
RIGHT card "Keuntungan Member" with gold icons list: "Sisa jam disimpan, bisa dipakai di kunjungan berikutnya", "Beli paket sendiri dari PC tanpa antre", "Bisa beli Paket 100 Jam (hemat Rp200.000)".
Info box gold border: "Daftar member wajib beli Paket 10 Jam atau 100 Jam dalam 1 kali bayar."
Package mini row: "10 JAM Rp65.000 · berlaku 48 jam" (selected), "100 JAM Rp600.000 · berlaku 30 hari".
Bottom: total "Rp65.000" gold, buttons primary "BAYAR QRIS", gold "BAYAR TUNAI".

STYLE (use exactly): Full-screen dark gaming e-sport look based on the "C3NeT" warnet logo (blue "C", gold "3", silver chrome "NeT", orange Wi-Fi symbol, tagline "WARNET • E-SPORT • GAMING"). Background: deep navy #0B0F1A with a soft radial blue glow #1E90FF at 15% opacity in the top-left and gold glow #FF8A00 at 10% in the bottom-right, plus faint diagonal tech lines. Panels: glass cards #151C2E at 85% opacity, 1px border #24304A, 16px corner radius, soft shadow. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange gradient #FFC93C to #FF8A00, silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3, red #EF4444 for errors, green #22C55E for success. Font: "Rajdhani" Bold for headings, timers and big numbers (uppercase), "Inter" for body text. Big touch-friendly inputs (56px tall, dark fill #0F1526, blue focus border). Primary button = blue gradient with glow; secondary button = gold gradient with dark text #0B0F1A. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## PC-07 · Member Masuk — Pilih/Saldo

```text
Create one full-screen PC screen, 1920 x 1080, named "PC-07 Saldo Member".
This shows after member login when ready to start.
Top: "Halo, rizky_gg!" big, chip "PC 07 · Regular".
Main card "SALDO REGULAR" big "61 j 20 m" in blue Rajdhani, green tag "Bisa dipakai di PC ini". Inside it a list "Paket aktif": row 1 "5 Jam · sisa 3 j 20 m · hangus 08 Des 20:00" with orange tag "Dipakai duluan"; row 2 "100 Jam · sisa 58 j 0 m · hangus 01 Jan 2027 14:10". Next to it two small dimmed cards: "SALDO PREMIUM 0 j" (gold, tag "Hanya untuk PC Premium") and "SALDO VIP 0 j" (purple, tag "Hanya untuk PC VIP").
Buttons: big primary "MULAI MAIN", gold "TAMBAH JAM", ghost "Keluar".
Second variant shown smaller at bottom right (card 600px): empty state — "Saldo Regular kamu habis" with gold button "BELI PAKET".
Third variant shown smaller at bottom left (card 600px), for members moved from old data: title "GANTI PASSWORD SEMENTARA", text "Akun kamu dibuat dari data paket lama. Silakan buat password baru.", inputs "Password sementara", "Password baru", "Ulangi password baru", primary "SIMPAN".

STYLE (use exactly): Full-screen dark gaming e-sport look based on the "C3NeT" warnet logo (blue "C", gold "3", silver chrome "NeT", orange Wi-Fi symbol, tagline "WARNET • E-SPORT • GAMING"). Background: deep navy #0B0F1A with a soft radial blue glow #1E90FF at 15% opacity in the top-left and gold glow #FF8A00 at 10% in the bottom-right, plus faint diagonal tech lines. Panels: glass cards #151C2E at 85% opacity, 1px border #24304A, 16px corner radius, soft shadow. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange gradient #FFC93C to #FF8A00, silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3, red #EF4444 for errors, green #22C55E for success. Font: "Rajdhani" Bold for headings, timers and big numbers (uppercase), "Inter" for body text. Big touch-friendly inputs (56px tall, dark fill #0F1526, blue focus border). Primary button = blue gradient with glow; secondary button = gold gradient with dark text #0B0F1A. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## PC-08 · Widget Sisa Waktu (saat main)

```text
Create one screen 1920 x 1080 named "PC-08 Widget Waktu".
Background: a blurred placeholder game screenshot (dark).
TOP RIGHT corner: small floating widget 300 x 96px, glass dark #151C2E 90%, 12px radius, blue left bar: label "SISA WAKTU" muted, timer "01:24:10" big Rajdhani white, line "rizky_gg · PC 07", small gold button "+ Tambah Waktu", minimize icon.
Show 3 other widget variants stacked at the right edge for reference with labels:
- Warning 10 min: widget border orange, timer "00:09:58" orange, toast below: "Waktu tinggal 10 menit".
- Warning 1 min: widget red pulsing glow, timer "00:00:59" red, toast "Waktu tinggal 1 menit! Simpan permainanmu."
- Collapsed: tiny pill "01:24" with clock icon.
- Package expired during play: toast orange "Paket 5 Jam kamu sudah hangus (sisa 20 mnt hilang). Sisa waktu sekarang 58 j 0 m."

STYLE (use exactly): Full-screen dark gaming e-sport look based on the "C3NeT" warnet logo (blue "C", gold "3", silver chrome "NeT", orange Wi-Fi symbol, tagline "WARNET • E-SPORT • GAMING"). Background: deep navy #0B0F1A with a soft radial blue glow #1E90FF at 15% opacity in the top-left and gold glow #FF8A00 at 10% in the bottom-right, plus faint diagonal tech lines. Panels: glass cards #151C2E at 85% opacity, 1px border #24304A, 16px corner radius, soft shadow. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange gradient #FFC93C to #FF8A00, silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3, red #EF4444 for errors, green #22C55E for success. Font: "Rajdhani" Bold for headings, timers and big numbers (uppercase), "Inter" for body text. Big touch-friendly inputs (56px tall, dark fill #0F1526, blue focus border). Primary button = blue gradient with glow; secondary button = gold gradient with dark text #0B0F1A. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## PC-09 · Waktu Habis — Masa Tenggang

```text
Create one full-screen PC lock screen, 1920 x 1080, named "PC-09 Waktu Habis".
Dark overlay with red-orange glow.
Center card 760px: hourglass icon in orange glow, title "WAKTU KAMU HABIS". Text: "Aplikasi masih terbuka. Tambah waktu sebelum hitungan selesai agar permainan tidak tertutup."
Huge countdown "01:32" in orange Rajdhani with circular progress ring.
Quick add-time options as package cards: "1 JAM Rp8.000", "5 JAM Rp35.000" (selected), "10 JAM Rp65.000", each with small validity line ("s/d tutup hari ini", "24 jam", "48 jam").
Buttons: primary "BAYAR QRIS", gold "BAYAR TUNAI".
Small text muted bottom: "Jika tidak ditambah, kamu akan otomatis keluar dan aplikasi ditutup."
Chip top left "PC 07 · Regular", user "Tamu · 482913".

STYLE (use exactly): Full-screen dark gaming e-sport look based on the "C3NeT" warnet logo (blue "C", gold "3", silver chrome "NeT", orange Wi-Fi symbol, tagline "WARNET • E-SPORT • GAMING"). Background: deep navy #0B0F1A with a soft radial blue glow #1E90FF at 15% opacity in the top-left and gold glow #FF8A00 at 10% in the bottom-right, plus faint diagonal tech lines. Panels: glass cards #151C2E at 85% opacity, 1px border #24304A, 16px corner radius, soft shadow. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange gradient #FFC93C to #FF8A00, silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3, red #EF4444 for errors, green #22C55E for success. Font: "Rajdhani" Bold for headings, timers and big numbers (uppercase), "Inter" for body text. Big touch-friendly inputs (56px tall, dark fill #0F1526, blue focus border). Primary button = blue gradient with glow; secondary button = gold gradient with dark text #0B0F1A. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## PC-10 · Menghubungkan ke Server

```text
Create one full-screen PC lock screen, 1920 x 1080, named "PC-10 Menghubungkan".
Center: Logo placeholder at the place shown: text logo "C3NeT" where "C" is chrome blue #1E90FF, "3" is gold #FFA515, "NeT" is silver #C9D1DC, small orange Wi-Fi icon above the "T", and a slanted dark banner below with "WARNET • E-SPORT • GAMING" in white with an orange underline. Below the logo a large animated-looking loader ring in blue with gold dot.
Title "MENGHUBUNGKAN KE SERVER..." white. Text muted: "Tenang, waktu kamu tidak berkurang selama layar ini tampil."
Small status chip orange: "Koneksi terputus · mencoba lagi (3)".
Bottom chip "PC 07 · Regular". No buttons.

STYLE (use exactly): Full-screen dark gaming e-sport look based on the "C3NeT" warnet logo (blue "C", gold "3", silver chrome "NeT", orange Wi-Fi symbol, tagline "WARNET • E-SPORT • GAMING"). Background: deep navy #0B0F1A with a soft radial blue glow #1E90FF at 15% opacity in the top-left and gold glow #FF8A00 at 10% in the bottom-right, plus faint diagonal tech lines. Panels: glass cards #151C2E at 85% opacity, 1px border #24304A, 16px corner radius, soft shadow. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange gradient #FFC93C to #FF8A00, silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3, red #EF4444 for errors, green #22C55E for success. Font: "Rajdhani" Bold for headings, timers and big numbers (uppercase), "Inter" for body text. Big touch-friendly inputs (56px tall, dark fill #0F1526, blue focus border). Primary button = blue gradient with glow; secondary button = gold gradient with dark text #0B0F1A. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## PC-11 · PC Belum Terdaftar (Pairing)

```text
Create one full-screen PC screen, 1920 x 1080, named "PC-11 Pairing".
Center glass card 640px: Logo placeholder at the place shown: text logo "C3NeT" where "C" is chrome blue #1E90FF, "3" is gold #FFA515, "NeT" is silver #C9D1DC, small orange Wi-Fi icon above the "T", and a slanted dark banner below with "WARNET • E-SPORT • GAMING" in white with an orange underline. small at top. Title "PC BELUM TERDAFTAR". Text: "Minta operator mendaftarkan PC ini dengan kode di bawah."
Big pairing code in 6 boxes "4 8 2 9 1 3" gold gradient numbers.
Info rows: "Alamat IP: 192.168.1.27", "Kode berlaku 09:12" orange.
Status with loader: "Menunggu operator...".

STYLE (use exactly): Full-screen dark gaming e-sport look based on the "C3NeT" warnet logo (blue "C", gold "3", silver chrome "NeT", orange Wi-Fi symbol, tagline "WARNET • E-SPORT • GAMING"). Background: deep navy #0B0F1A with a soft radial blue glow #1E90FF at 15% opacity in the top-left and gold glow #FF8A00 at 10% in the bottom-right, plus faint diagonal tech lines. Panels: glass cards #151C2E at 85% opacity, 1px border #24304A, 16px corner radius, soft shadow. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange gradient #FFC93C to #FF8A00, silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3, red #EF4444 for errors, green #22C55E for success. Font: "Rajdhani" Bold for headings, timers and big numbers (uppercase), "Inter" for body text. Big touch-friendly inputs (56px tall, dark fill #0F1526, blue focus border). Primary button = blue gradient with glow; secondary button = gold gradient with dark text #0B0F1A. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```

## PC-12 · Halaman Tambah Waktu (Tamu, saat main)

```text
Create one full-screen PC screen, 1920 x 1080, named "PC-12 Tambah Waktu Tamu".
Dark blurred game background with center glass card 900px.
Title "TAMBAH WAKTU". Chip "Tamu · Tiket 482913 · PC 07 Regular". Info: "Sisa waktu: 00:12:40" and "Jam di tiket ini berlaku sampai 08 Des 20:00".
Option cards row: "1 JAM Rp8.000 · s/d tutup hari ini" (selected blue glow), "5 JAM Rp35.000 · berlaku 24 jam", "10 JAM Rp65.000 · berlaku 48 jam". Muted note: "Tiap paket punya masa berlaku sendiri. Paket 100 Jam khusus member."
Total row "Total Rp8.000" gold.
Buttons: primary "BAYAR QRIS", gold "BAYAR TUNAI", ghost "Tutup" (X icon top right).

STYLE (use exactly): Full-screen dark gaming e-sport look based on the "C3NeT" warnet logo (blue "C", gold "3", silver chrome "NeT", orange Wi-Fi symbol, tagline "WARNET • E-SPORT • GAMING"). Background: deep navy #0B0F1A with a soft radial blue glow #1E90FF at 15% opacity in the top-left and gold glow #FF8A00 at 10% in the bottom-right, plus faint diagonal tech lines. Panels: glass cards #151C2E at 85% opacity, 1px border #24304A, 16px corner radius, soft shadow. Primary blue #1E90FF (glow #4FC3FF), accent gold/orange gradient #FFC93C to #FF8A00, silver/chrome text #C9D1DC, white headings #FFFFFF, muted text #7D8AA3, red #EF4444 for errors, green #22C55E for success. Font: "Rajdhani" Bold for headings, timers and big numbers (uppercase), "Inter" for body text. Big touch-friendly inputs (56px tall, dark fill #0F1526, blue focus border). Primary button = blue gradient with glow; secondary button = gold gradient with dark text #0B0F1A. All text in Bahasa Indonesia. Currency format "Rp45.000".

Make only this one screen as a single frame. Do not create components, styles or a design system. Use realistic sample data as written.
```
