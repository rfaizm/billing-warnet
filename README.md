# Warnet Billing C3NeT

Copyright (c) 2026 Faiz. All rights reserved.

## Cara menjalankan tes

```
dotnet test
```

## Cara menjalankan aplikasi operator

```
dotnet run --project src/Warnet.Operator
```

Akun demo (hanya untuk dev): `budi` / `1234` dan `andi` / `1234`.

Database: `C:\ProgramData\Warnet\warnet.db`.
Untuk mencoba tanpa mengubah database asli, pakai file lain:

```
$env:WARNET_DB = "E:\coba\test.db"; dotnet run --project src/Warnet.Operator
```

## Kunci Midtrans (QRIS sandbox)

Kunci **tidak boleh** ditulis di file mana pun di repo ini. Simpan dengan `dotnet user-secrets`
(tersimpan di luar folder proyek). Jalankan sendiri di terminal, di folder repo:

```
dotnet user-secrets set "Midtrans:ServerKey" "ISI-SERVER-KEY-SANDBOX" --project src/Warnet.Operator
dotnet user-secrets set "Midtrans:ClientKey" "ISI-CLIENT-KEY-SANDBOX" --project src/Warnet.Operator
dotnet user-secrets set "Midtrans:SignatureSecretKey" "ISI-SIGNATURE-KEY" --project src/Warnet.Operator
```

Cek isinya: `dotnet user-secrets list --project src/Warnet.Operator`

- `Midtrans:IsProduction` tidak perlu diisi (default `false` = sandbox).
- Yang dipakai sekarang hanya **ServerKey** (untuk membuat QRIS, cek status, dan cek tanda tangan
  `signature_key`). ClientKey dan SignatureSecretKey disimpan untuk nanti.
- Tanpa ServerKey: tombol QRIS mati ("QRIS belum diatur"). Di build Debug ada tombol
  **Simulasi bayar (dev)** supaya QRIS bisa dicoba tanpa kunci.
