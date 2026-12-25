using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// Operator view: no prices. CartonSize only (Stok masuk "per kardus").
public sealed record StockRow(int ProductId, string Name, FnbCategory Category, int Stock, int Held, int LowLimit, bool Active, string? PhotoFile, int? CartonSize = null)
{
    public int Available => Stock - Held;
    public string Status => FnbRules.StockStatus(Available, LowLimit);
    public bool NeedsBuying => Active && Status != "Aman";
}

public sealed record StockHistoryRow(DateTime AtUtc, string Product, int Qty, string Type, string? Reason, string? Note, string? Operator, string? OrderNo, int StockAfter,
    string? PhotoFile = null, FnbCategory Category = FnbCategory.Makanan);

// Owner view of a product: with the cost price and profit.
public sealed record ProductRow(int Id, string Name, FnbCategory Category, long Price, long Cost, int LowLimit, bool Active, int Stock, string? PhotoFile,
    Carton? Carton = null)
{
    public long Profit => Price - Cost;
}

// Alur 8 "Stok": stock list, Stok masuk, Sesuaikan, history, and the owner tab "Produk & harga".
public sealed class StockService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, WriteLock writeLock, OwnerGate gate, PhotoStore photos)
{
    public const string ProductArea = "stok-produk";   // owner mode area (Produk & harga, cost price)

    public bool OwnerOpen => gate.IsOpen(ProductArea);

    public async Task<IReadOnlyList<StockRow>> ListAsync(string? search = null)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var held = await FoodService.HeldAsync(db, Now);
        var s = (search ?? "").Trim();
        return (await db.Products.OrderBy(p => p.Category).ThenBy(p => p.Name).ToListAsync())
            .Where(p => s.Length == 0 || p.Name.Contains(s, StringComparison.OrdinalIgnoreCase))
            .Select(p => new StockRow(p.Id, p.Name, p.Category, p.Stock, held.GetValueOrDefault(p.Id), p.LowStockLimit, p.Active, p.PhotoFile, p.CartonSize))
            .ToList();
    }

    // Menu badge: active products that are low or empty.
    public async Task<int> LowCountAsync() => (await ListAsync()).Count(r => r.NeedsBuying);

    // "+ Stok masuk": no prices, for everyone (the cost is changed only in Produk & harga). count = pieces, or cartons when
    // perCarton (pieces = cartons x the product's pieces per carton NOW; the history note keeps "2 kardus x 40").
    public async Task<StockRow> StockInAsync(OperatorSession op, int productId, int count, bool perCarton = false)
    {
        var who = op.Operator ?? throw new InvalidOperationException("Login dulu.");
        if (count <= 0) throw new InvalidOperationException("Jumlah stok masuk harus lebih dari 0.");
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var p = await db.Products.SingleAsync(x => x.Id == productId);
        var qty = count;
        string? note = null;
        if (perCarton)
        {
            var size = p.CartonSize ?? throw new InvalidOperationException("Produk ini tidak dibeli per kardus.");
            qty = checked(count * size);
            note = $"{count} kardus x {size}";
        }
        db.StockMovements.Add(new StockMovement(p, qty, StockMoveType.StockIn, Now, who.Id, note: note));
        db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.StockChanged, $"{p.Name}: stok masuk +{qty}{(note is null ? "" : $" ({note})")}"));
        await db.SaveChangesAsync();
        return await RowAsync(db, p);
    }

    // "Sesuaikan": the REAL count. Reason required, no owner PIN, logged with the operator name.
    public async Task<StockRow> AdjustAsync(OperatorSession op, int productId, int realCount, string? reason, string? note)
    {
        var who = op.Operator ?? throw new InvalidOperationException("Login dulu.");
        if (realCount < 0) throw new InvalidOperationException("Jumlah nyata tidak boleh minus.");
        if (FnbRules.ReasonError(FnbRules.AdjustReasons, reason, note) is { } error) throw new InvalidOperationException(error);
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var p = await db.Products.SingleAsync(x => x.Id == productId);
        if (realCount == p.Stock) throw new InvalidOperationException("Jumlahnya sama dengan stok sekarang. Tidak ada yang diubah.");
        var held = (await FoodService.HeldAsync(db, Now)).GetValueOrDefault(p.Id);
        if (realCount < held) throw new InvalidOperationException($"Tidak bisa: {held} sedang ditahan untuk pembayaran QRIS. Coba lagi setelah QR selesai.");
        var delta = realCount - p.Stock;
        db.StockMovements.Add(new StockMovement(p, delta, StockMoveType.Adjust, Now, who.Id, reason, note));
        db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.StockChanged, $"{p.Name}: sesuaikan {p.Stock - delta} -> {p.Stock}, {FnbRules.Text(reason!, note)}"));
        await db.SaveChangesAsync();
        return await RowAsync(db, p);
    }

    // Read only. Search: product, order number, reason, operator.
    public async Task<IReadOnlyList<StockHistoryRow>> HistoryAsync(string? search = null, int take = 300)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var products = await db.Products.ToDictionaryAsync(p => p.Id);
        var ops = await db.Operators.ToDictionaryAsync(o => o.Id, o => o.DisplayName);
        var rows = (await db.StockMovements.OrderByDescending(m => m.Id).Take(take).ToListAsync())
            .Select(m => new StockHistoryRow(m.AtUtc, products[m.ProductId].Name, m.Qty, m.TypeText, m.Reason, m.Note,
                m.OperatorId is { } o ? ops.GetValueOrDefault(o) : null, m.OrderNo, m.StockAfter, products[m.ProductId].PhotoFile, products[m.ProductId].Category));
        var s = (search ?? "").Trim();
        return s.Length == 0 ? rows.ToList()
            : rows.Where(r => new[] { r.Product, r.OrderNo, r.Reason, r.Note, r.Operator, r.Type }
                .Any(x => x?.Contains(s, StringComparison.OrdinalIgnoreCase) == true)).ToList();
    }

    // ---------- owner: Produk & harga ----------

    public async Task<IReadOnlyList<ProductRow>> ProductsAsync(string? search = null)
    {
        Owner();
        await using var db = await dbFactory.CreateDbContextAsync();
        var s = (search ?? "").Trim();
        return (await db.Products.OrderBy(p => p.Category).ThenBy(p => p.Name).ToListAsync())
            .Where(p => s.Length == 0 || p.Name.Contains(s, StringComparison.OrdinalIgnoreCase))
            .Select(p => new ProductRow(p.Id, p.Name, p.Category, p.Price, p.CostPrice, p.LowStockLimit, p.Active, p.Stock, p.PhotoFile,
                p.CartonPrice is { } cp && p.CartonSize is { } cs ? new Carton(cp, cs, p.ExtraCost) : null)).ToList();
    }

    // New (id null, stock 0) or change. photo = new photo bytes (null = keep). Returns a warning (cost >= price) or null.
    // carton = "Per kardus": the server calculates the cost from it (the given cost is ignored); null = "Per buah" (carton cleared).
    public async Task<string?> SaveProductAsync(OperatorSession op, int? id, string name, FnbCategory category, long price, long cost, int lowLimit,
        byte[]? photo = null, bool removePhoto = false, Carton? carton = null)
    {
        Owner();
        var who = op.Operator ?? throw new InvalidOperationException("Login dulu.");
        if (carton is not null)
        {
            if (FnbRules.CartonError(carton) is { } cartonError) throw new InvalidOperationException(cartonError);
            cost = FnbRules.CartonCost(carton);
        }
        if (FnbRules.ProductError(name, price, cost, lowLimit) is { } error) throw new InvalidOperationException(error);
        var file = photo is null ? null : photos.Save(photo);   // checks type / size, resizes
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var key = FnbRules.Key(name);
        if (await db.Products.AnyAsync(p => p.NameKey == key && p.Id != (id ?? 0))) throw new InvalidOperationException($"Nama \"{name.Trim()}\" sudah dipakai produk lain.");
        Product p;
        if (id is { } existing)
        {
            p = await db.Products.SingleAsync(x => x.Id == existing);
            p.Set(name, category, price, cost, lowLimit);
        }
        else db.Products.Add(p = new Product(name, category, price, cost, lowLimit, Now));
        p.SetCarton(carton);
        if (file is not null) p.SetPhoto(file);
        else if (removePhoto) p.SetPhoto(null);
        db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.ProductChanged, $"{(id is null ? "produk baru" : "ubah produk")}: {p.Name}, jual {price}, modal {cost}{(carton is null ? "" : $" (kardus {carton.Price}/{carton.Size} + {carton.Extra})")}"));
        await db.SaveChangesAsync();
        return FnbRules.CostWarning(price, cost);
    }

    // "Pilih / Ganti foto" (bytes) or "Hapus foto" (null = back to the icon). Owner only.
    public async Task SetPhotoAsync(OperatorSession op, int id, byte[]? photo)
    {
        Owner();
        var who = op.Operator ?? throw new InvalidOperationException("Login dulu.");
        var file = photo is null ? null : photos.Save(photo);   // checks type / size, resizes, upright
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var p = await db.Products.SingleAsync(x => x.Id == id);
        p.SetPhoto(file);
        db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.ProductChanged, $"{p.Name}: {(file is null ? "foto dihapus" : "foto diganti")}"));
        await db.SaveChangesAsync();
    }

    // "Nonaktifkan" / "Aktifkan". Refused while the product is held by an open QRIS.
    public async Task SetActiveAsync(OperatorSession op, int id, bool active)
    {
        Owner();
        var who = op.Operator ?? throw new InvalidOperationException("Login dulu.");
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var p = await db.Products.SingleAsync(x => x.Id == id);
        if (!active && (await FoodService.HeldAsync(db, Now)).GetValueOrDefault(id) > 0)
            throw new InvalidOperationException($"{p.Name} sedang ditahan untuk pembayaran QRIS. Coba lagi setelah QR selesai.");
        p.SetActive(active);
        db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.ProductChanged, $"{p.Name}: {(active ? "diaktifkan" : "dinonaktifkan")}"));
        await db.SaveChangesAsync();
    }

    private void Owner()
    {
        if (!OwnerOpen) throw new InvalidOperationException("Khusus owner: buka dengan PIN owner dulu.");
    }

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private async Task<StockRow> RowAsync(WarnetDbContext db, Product p) =>
        new(p.Id, p.Name, p.Category, p.Stock, (await FoodService.HeldAsync(db, Now)).GetValueOrDefault(p.Id), p.LowStockLimit, p.Active, p.PhotoFile);
}
