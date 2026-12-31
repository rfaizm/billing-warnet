using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// What a customer or the POS sees. NEVER contains the cost price.
public sealed record MenuItem(int ProductId, string Name, FnbCategory Category, long Price, int Available, int LowLimit, string? PhotoFile)
{
    public bool SoldOut => Available <= 0;
    public bool Low => !SoldOut && Available <= LowLimit;
}

public sealed record CartLine(int ProductId, int Qty);

public sealed record FoodItemView(string Name, int Qty, long Price);

public sealed record FoodOrderView(
    int Id, string? No, FoodSource Source, int? PcNumber, IReadOnlyList<FoodItemView> Items, string? Note, FoodStatus Status,
    DateTime? PaidAtUtc, string Method, long Total, bool StockShort, string? NotServedReason, int? PaymentId)
{
    public string Destination => PcNumber is { } n ? $"PC {n:00}" : "Ambil di kasir";
    public string StatusText => FnbRules.StatusText(Status);
    public string ItemsText => string.Join(", ", Items.Select(i => $"{i.Name} ×{i.Qty}"));
}

public sealed record FoodSaleResult(FoodOrderView Order, long Change, IReadOnlyList<string> LowStock);

// Alur 8: POS F&B (counter), food orders from customer PCs, "Pesanan Makanan".
// Stock hold: available = stock − held; held = items of food orders whose QRIS is still open (pending, not expired).
// Hold + sale run under the write lock in one DB transaction: two buyers can never take the last item.
public sealed class FoodService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, WriteLock writeLock, SaleService sales)
{
    public event Action? Changed;   // a new paid order / status change: screens redraw

    // ---------- menu ----------

    public async Task<IReadOnlyList<MenuItem>> MenuAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var held = await HeldAsync(db, Now);
        return (await db.Products.Where(p => p.Active).OrderBy(p => p.Category).ThenBy(p => p.Name).ToListAsync())
            .Select(p => new MenuItem(p.Id, p.Name, p.Category, p.Price, p.Stock - held.GetValueOrDefault(p.Id), p.LowStockLimit, p.PhotoFile))
            .ToList();
    }

    // Pieces held per product by open food QRIS (pending payment, not expired). Derived, so an app restart leaves nothing stuck.
    internal static async Task<Dictionary<int, int>> HeldAsync(WarnetDbContext db, DateTime nowUtc, int? exceptOrderId = null)
    {
        var openPayments = db.Payments.Where(p => p.Kind == SaleKind.Food && p.Status == PaymentStatus.Pending
            && (p.ExpiresAtUtc == null || p.ExpiresAtUtc > nowUtc)).Select(p => (int?)p.Id);
        return await db.FoodOrders
            .Where(o => o.Status == FoodStatus.AwaitingPayment && openPayments.Contains(o.PaymentId) && o.Id != (exceptOrderId ?? 0))
            .SelectMany(o => o.Items)
            .GroupBy(i => i.ProductId)
            .Select(g => new { g.Key, Qty = g.Sum(i => i.Qty) })
            .ToDictionaryAsync(x => x.Key, x => x.Qty);
    }

    // ---------- counter (POS) ----------

    public bool QrisAvailable => sales.QrisAvailable;

    // Cash: paid now. pcId = deliver to that PC, null = "Ambil di kasir" (done at once).
    public async Task<FoodSaleResult> PayCashAsync(OperatorSession op, IReadOnlyList<CartLine> cart, int? pcId, string? note, long received)
    {
        var (who, shift) = Who(op);
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var order = await NewOrderAsync(db, FoodSource.Counter, cart, pcId, note);
        if (received < order.Total) throw new InvalidOperationException($"Uang kurang {Fmt.Rp(order.Total - received)}.");

        var payment = new Payment(SaleKind.Food, 0, 0, order.Total, PaymentMethod.Cash, who.Id, shift.Id, Now);
        payment.SetCashReceived(received);
        db.Payments.Add(payment);
        await db.SaveChangesAsync();
        order.SetPayment(payment.Id);
        db.FoodOrders.Add(order);
        await db.SaveChangesAsync();

        payment.MarkPaid(Now);
        await FulfilAsync(db, payment, Now);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        Changed?.Invoke();
        return new FoodSaleResult(await ViewAsync(db, order), received - order.Total, await LowAfterAsync(db, order));
    }

    // QRIS at the counter: the stock is held while the QR is open. Returns the payment (QR inside).
    public async Task<(FoodOrderView Order, Payment Payment)> StartQrisAsync(OperatorSession op, IReadOnlyList<CartLine> cart, int? pcId, string? note)
    {
        var (who, shift) = Who(op);
        if (!sales.QrisAvailable) throw new InvalidOperationException("QRIS tidak tersedia. Pakai Tunai.");
        var (orderId, paymentId) = await HoldAsync(FoodSource.Counter, cart, pcId, note, who.Id, shift.Id, paymentPcId: null);
        var payment = await sales.AttachQrisAsync(paymentId);
        await using var db = await dbFactory.CreateDbContextAsync();
        return (await ViewAsync(db, await db.FoodOrders.Include(o => o.Items).SingleAsync(o => o.Id == orderId)), payment);
    }

    // Result of a counter QRIS (after it was paid): order view + low stock warning.
    public async Task<FoodSaleResult> ResultAsync(int paymentId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var order = await db.FoodOrders.Include(o => o.Items).SingleAsync(o => o.PaymentId == paymentId);
        return new FoodSaleResult(await ViewAsync(db, order), 0, await LowAfterAsync(db, order));
    }

    // ---------- customer PC ----------

    // Why a PC cannot order now, or null.
    public async Task<string?> PcBlockedAsync(int pcId)
    {
        if (!sales.QrisAvailable) return "QRIS tidak tersedia. Pesan makanan di kasir.";
        await using var db = await dbFactory.CreateDbContextAsync();
        if (!await db.Shifts.AnyAsync(s => s.ClosedAtUtc == null)) return "Kasir belum buka. Coba lagi nanti.";
        var session = await db.Sessions.SingleOrDefaultAsync(s => s.PcId == pcId && s.State != SessionState.Ended);
        if (session is not { State: SessionState.Active, Paused: PauseKind.None }) return "Pesan makanan hanya saat PC sedang dipakai.";
        return null;
    }

    // Order from the customer PC: QRIS only. The server decides price, stock and PC number.
    public async Task<Payment> StartPcQrisAsync(int pcId, IReadOnlyList<CartLine> cart, string? note)
    {
        if (await PcBlockedAsync(pcId) is { } why) throw new InvalidOperationException(why);
        if (await OpenPcQrisAsync(pcId) is { } open) return open;   // one at a time
        await using (var db0 = await dbFactory.CreateDbContextAsync())
        {
            var shift = await db0.Shifts.SingleAsync(s => s.ClosedAtUtc == null);
            var (_, paymentId) = await HoldAsync(FoodSource.Pc, cart, pcId, note, shift.OperatorId, shift.Id, paymentPcId: pcId);
            return await sales.AttachQrisAsync(paymentId);
        }
    }

    // The food QRIS shown on this PC, if any.
    public async Task<Payment?> OpenPcQrisAsync(int pcId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = Now;
        return await db.Payments.Where(p => p.Kind == SaleKind.Food && p.PcId == pcId && p.Status == PaymentStatus.Pending
                && p.Method == PaymentMethod.Qris && p.ExpiresAtUtc > now)
            .OrderByDescending(p => p.Id).FirstOrDefaultAsync();
    }

    public async Task CancelPcQrisAsync(int pcId)
    {
        if (await OpenPcQrisAsync(pcId) is { } p) await sales.CancelQrisAsync(p.Id);
    }

    // Latest paid order of this PC (last 3 hours): the widget shows its status.
    public const int PcStatusHours = 3;   // the PC widget shows a food order paid in the last 3 hours

    public async Task<FoodOrderView?> LatestForPcAsync(int pcId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var since = Now.AddHours(-PcStatusHours);
        var order = await db.FoodOrders.Include(o => o.Items)
            .Where(o => o.PcId == pcId && o.Source == FoodSource.Pc && o.PaidAtUtc > since)
            .OrderByDescending(o => o.Id).FirstOrDefaultAsync();
        return order is null ? null : await ViewAsync(db, order);
    }

    // ---------- Pesanan Makanan ----------

    // Active (Baru / Diproses), or everything paid today. Search: order number or PC number ("7", "07", "PC 7").
    public async Task<IReadOnlyList<FoodOrderView>> ListAsync(bool activeOnly, string? search = null)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var (from, _) = TransactionService.DayUtc(DateOnly.FromDateTime(Fmt.ToJakarta(Now)));
        var q = db.FoodOrders.Include(o => o.Items).Where(o => o.Status != FoodStatus.AwaitingPayment);
        q = activeOnly ? q.Where(o => o.Status == FoodStatus.New || o.Status == FoodStatus.Cooking) : q.Where(o => o.PaidAtUtc >= from);
        var views = new List<FoodOrderView>();
        foreach (var o in await q.OrderBy(o => o.PaidAtUtc).ToListAsync()) views.Add(await ViewAsync(db, o));
        var s = (search ?? "").Trim();
        if (s.Length == 0) return views;
        var pc = FnbRules.PcNumber(s);
        return views.Where(v => (v.No ?? "").Contains(s, StringComparison.OrdinalIgnoreCase) || (pc is not null && v.PcNumber == pc)).ToList();
    }

    public async Task<int> CountNewAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.FoodOrders.CountAsync(o => o.Status == FoodStatus.New || o.Status == FoodStatus.Cooking);
    }

    // Baru -> Diproses -> Diantar.
    public async Task<FoodOrderView> AdvanceAsync(OperatorSession op, int orderId)
    {
        var (who, _) = Who(op);
        using var _lock = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var order = await db.FoodOrders.Include(o => o.Items).SingleAsync(o => o.Id == orderId);
        order.Advance(Now);
        db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.FoodStatus, $"{order.No}: {FnbRules.StatusText(order.Status)}"));
        await db.SaveChangesAsync();
        Changed?.Invoke();
        return await ViewAsync(db, order);
    }

    // "Tidak bisa disajikan": money back in CASH, and NOT income any more (Faiz, 24 Des: "Tidak dihitung"). Stock is NOT returned.
    // Sold in this open shift -> like a void (Alur 5): the sale line is marked; QRIS also gets an "Uang kembali" line.
    //   (cash 29.000 then unserved: drawer net 0; QRIS 29.000 then unserved: drawer -29.000)
    // Sold in an earlier, closed shift -> that shift stays as saved; today's shift gets an FnbRefund line (drawer and income -29.000).
    public async Task<FoodOrderView> NotServedAsync(OperatorSession op, int orderId, string? reason, string? note)
    {
        var (who, shift) = Who(op);
        if (FnbRules.ReasonError(FnbRules.NotServedReasons, reason, note) is { } error) throw new InvalidOperationException(error);
        using var _lock = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var order = await db.FoodOrders.Include(o => o.Items).SingleAsync(o => o.Id == orderId);
        var why = FnbRules.Text(reason!, note);
        order.MarkNotServed(why, Now);   // only once (only from Baru / Diproses)
        var sale = await db.LedgerEntries.SingleAsync(l => l.RefType == "FoodOrder" && l.RefId == order.Id
            && (l.Source == LedgerSource.FnbCash || l.Source == LedgerSource.FnbQris));
        var saleShiftOpen = await db.Shifts.AnyAsync(s => s.Id == sale.ShiftId && s.ClosedAtUtc == null);
        if (saleShiftOpen)
        {
            db.LedgerVoids.Add(new LedgerVoid(sale.Id, Now, who.Id, VoidReasons.NotServedPrefix, why));
            if (sale.Source == LedgerSource.FnbQris) db.LedgerEntries.Add(LedgerEntry.FoodRefund(sale, who.Id, shift.Id, Now, order.No!, closedShift: false));
        }
        else db.LedgerEntries.Add(LedgerEntry.FoodRefund(sale, who.Id, shift.Id, Now, order.No!, closedShift: true));
        db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.FoodNotServed, $"{order.No}: {why}, uang kembali {order.Total}"));
        await db.SaveChangesAsync();
        Changed?.Invoke();
        return await ViewAsync(db, order);
    }

    // Receipt text (58 mm).
    public static IReadOnlyList<string> ReceiptLines(FoodSaleResult r, int paperMm = 58)
    {
        var w = paperMm >= 80 ? 48 : 32;
        string Row(string l, string v) => l.Length + 1 + v.Length <= w ? l + v.PadLeft(w - l.Length) : $"{l}\n{v.PadLeft(w)}";
        string Center(string t) => t.Length >= w ? t[..w] : t.PadLeft((w + t.Length) / 2).PadRight(w);
        var o = r.Order;
        var lines = new List<string> { Center("C3NeT"), Center("STRUK F&B"), new('-', w), Row("No", o.No ?? "-"),
            Row("Jam", o.PaidAtUtc is { } t ? Fmt.ToJakarta(t).ToString("dd-MM-yyyy HH:mm") : "-"), Row("Antar ke", o.Destination), new('-', w) };
        foreach (var i in o.Items) lines.Add(Row($"{i.Name} x{i.Qty}", Fmt.Rp(i.Price * i.Qty)));
        lines.AddRange([new('-', w), Row("TOTAL", Fmt.Rp(o.Total)), Row("Bayar", o.Method)]);
        if (r.Change > 0) lines.Add(Row("Kembalian", Fmt.Rp(r.Change)));
        if (o.Note is not null) lines.Add("Catatan: " + o.Note);
        lines.Add(Center("Terima kasih"));
        return lines.SelectMany(l => l.Split('\n')).ToList();
    }

    // ---------- inside ----------

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private static (Operator Who, Shift Shift) Who(OperatorSession op) =>
        op is { Operator: { } o, Shift: { } s } ? (o, s) : throw new InvalidOperationException("Login dan buka shift dulu.");

    // Order + pending QRIS payment saved together: from now on the items are held.
    private async Task<(int OrderId, int PaymentId)> HoldAsync(FoodSource source, IReadOnlyList<CartLine> cart, int? pcId, string? note,
        int operatorId, int shiftId, int? paymentPcId)
    {
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var order = await NewOrderAsync(db, source, cart, pcId, note);
        var payment = new Payment(SaleKind.Food, 0, 0, order.Total, PaymentMethod.Qris, operatorId, shiftId, Now, paymentPcId);
        db.Payments.Add(payment);
        await db.SaveChangesAsync();
        order.SetPayment(payment.Id);
        db.FoodOrders.Add(order);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return (order.Id, payment.Id);
    }

    // Checks the cart against what is available NOW (inside the write lock) and builds the order with price + cost copies.
    private async Task<FoodOrder> NewOrderAsync(WarnetDbContext db, FoodSource source, IReadOnlyList<CartLine> cart, int? pcId, string? note)
    {
        var lines = cart.Where(l => l.Qty > 0).GroupBy(l => l.ProductId).Select(g => new CartLine(g.Key, g.Sum(l => l.Qty))).ToList();
        if (lines.Count == 0) throw new InvalidOperationException("Keranjang masih kosong.");
        if ((note ?? "").Trim().Length > FnbRules.MaxNote) throw new InvalidOperationException($"Catatan maksimal {FnbRules.MaxNote} huruf.");
        if (pcId is { } id)
        {
            var pc = await db.Pcs.SingleAsync(p => p.Id == id);
            if (!await db.Sessions.AnyAsync(s => s.PcId == id && s.State != SessionState.Ended))
                throw new InvalidOperationException($"PC {pc.Number:00} tidak sedang dipakai.");
        }
        var held = await HeldAsync(db, Now);
        var ids = lines.Select(l => l.ProductId).ToList();
        var products = await db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var items = new List<FoodOrderItem>();
        foreach (var l in lines)
        {
            if (!products.TryGetValue(l.ProductId, out var p) || !p.Active) throw new InvalidOperationException("Produk tidak tersedia.");
            var available = p.Stock - held.GetValueOrDefault(p.Id);
            if (l.Qty > available) throw new InvalidOperationException($"Stok {p.Name} tinggal {Math.Max(0, available)}.");
            items.Add(new FoodOrderItem(p, l.Qty));
        }
        return new FoodOrder(source, pcId, note, items, Now);
    }

    // Paid (cash now, or QRIS paid -> called from SaleService). Only once per payment.
    // Stock out, number P/M, F&B income line. Paid after the hold ended and the stock is gone -> kept + flagged for the operator.
    internal static async Task FulfilAsync(WarnetDbContext db, Payment payment, DateTime nowUtc)
    {
        var order = await db.FoodOrders.Include(o => o.Items).SingleAsync(o => o.PaymentId == payment.Id);
        if (order.Status != FoodStatus.AwaitingPayment) return;

        var heldByOthers = await HeldAsync(db, nowUtc, exceptOrderId: order.Id);
        var ids = order.Items.Select(i => i.ProductId).ToList();
        var products = await db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var shortOfStock = order.Items.Any(i => products[i.ProductId].Stock - heldByOthers.GetValueOrDefault(i.ProductId) < i.Qty);

        var key = order.Source == FoodSource.Counter ? Setting.FoodSeqCounter : Setting.FoodSeqPc;
        var seq = await db.Settings.SingleOrDefaultAsync(s => s.Key == key);
        var next = (seq is null ? 0 : int.Parse(seq.Value)) + 1;
        if (seq is null) db.Settings.Add(new Setting(key, next.ToString()));
        else seq.Set(next.ToString());
        var no = $"{(order.Source == FoodSource.Counter ? "P" : "M")}{next:000}";

        order.MarkPaid(no, nowUtc, shortOfStock);
        if (!shortOfStock)
            foreach (var i in order.Items)
                db.StockMovements.Add(new StockMovement(products[i.ProductId], -i.Qty, StockMoveType.Sold, nowUtc, payment.OperatorId, orderNo: no));

        var dest = order.PcId is { } pcId ? $"PC {await db.Pcs.Where(p => p.Id == pcId).Select(p => p.Number).SingleAsync():00}" : "Ambil di kasir";
        var text = $"F&B {no} · {dest} · {FnbRules.ItemsText(order.Items)}";
        db.LedgerEntries.Add(new LedgerEntry(nowUtc, payment, "FoodOrder", order.Id, text));
        db.AuditLogs.Add(new AuditLog(nowUtc, payment.OperatorId, AuditActions.FoodPaid,
            $"{text}, {payment.Method}, {payment.Amount}{(shortOfStock ? ", DIBAYAR SETELAH TAHANAN HABIS: STOK KURANG" : "")}"));
    }

    // Products of this order that are low / empty now (for the success pop-up).
    private static async Task<IReadOnlyList<string>> LowAfterAsync(WarnetDbContext db, FoodOrder order)
    {
        var ids = order.Items.Select(i => i.ProductId).ToList();
        return (await db.Products.Where(p => ids.Contains(p.Id)).ToListAsync())
            .Where(p => p.Stock <= p.LowStockLimit).Select(p => p.Stock <= 0 ? $"{p.Name} HABIS" : $"{p.Name} sisa {p.Stock}").ToList();
    }

    internal static async Task<FoodOrderView> ViewAsync(WarnetDbContext db, FoodOrder o)
    {
        int? pcNumber = o.PcId is { } id ? await db.Pcs.Where(p => p.Id == id).Select(p => p.Number).SingleAsync() : null;
        var method = o.PaymentId is { } pid
            ? await db.Payments.Where(p => p.Id == pid).Select(p => p.Method == PaymentMethod.Cash ? "Tunai" : "QRIS").SingleAsync() : "-";
        return new FoodOrderView(o.Id, o.No, o.Source, pcNumber, o.Items.Select(i => new FoodItemView(i.Name, i.Qty, i.Price)).ToList(),
            o.Note, o.Status, o.PaidAtUtc, method, o.Total, o.StockShort, o.NotServedReason, o.PaymentId);
    }

#if DEBUG
    // DEV ONLY (Debug build): photos from the repo folder "f&b" (read only) for products WITHOUT a photo that the owner never
    // chose or removed ("Hapus foto" stays removed). Matched by file name. Backup of the database before the first write.
    // Returns "file -> product" for the log.
    public static IReadOnlyList<string> ImportDevPhotos(IDbContextFactory<WarnetDbContext> factory, PhotoStore photos, string? folder)
    {
        if (folder is null || !Directory.Exists(folder)) return [];
        string[] exts = [".jpg", ".jpeg", ".png", ".webp"];
        var files = Directory.GetFiles(folder).Where(f => exts.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
        using var db = factory.CreateDbContext();
        var todo = db.Products.Where(p => p.PhotoFile == null && !p.PhotoChosen).ToList();
        if (files.Count == 0 || todo.Count == 0) return [];
        // Match against ALL products: a file only goes to its own best product (never to a "second best" one).
        var all = db.Products.Select(p => new { p.Id, p.Name }).ToList().Select(p => (p.Id, p.Name));
        var picks = FnbRules.MatchPhotos(files.Select(f => Path.GetFileName(f)), all)
            .Where(kv => kv.Value is { } id && todo.Any(p => p.Id == id)).ToList();
        if (picks.Count == 0) return [];

        BackupDatabase(db);
        var done = new List<string>();
        foreach (var (file, id) in picks)
        {
            try
            {
                var product = todo.Single(p => p.Id == id);
                product.SetPhoto(photos.Save(File.ReadAllBytes(Path.Combine(folder, file))), byOwner: false);
                done.Add($"{file} -> {product.Name}");
            }
            catch (InvalidOperationException) { /* not a usable image: keep the icon */ }
        }
        db.SaveChanges();
        return done;
    }

    private static void BackupDatabase(WarnetDbContext db)
    {
        var cs = db.Database.GetConnectionString();
        var path = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(cs).DataSource;
        if (string.IsNullOrEmpty(path) || path == ":memory:" || !File.Exists(path)) return;
        using var src = new Microsoft.Data.Sqlite.SqliteConnection(cs);
        using var dst = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}.sebelum-foto-{DateTime.Now:yyyyMMdd-HHmmss}.bak");
        src.Open();
        dst.Open();
        src.BackupDatabase(dst);
    }

    // DEV DATA ONLY (Debug build): sample products when there are none (selling / cost, stock).
    public static void AddDemoProducts(IDbContextFactory<WarnetDbContext> factory, DateTime nowUtc)
    {
        using var db = factory.CreateDbContext();
        if (db.Products.Any()) return;
        (string, FnbCategory, long, long, int)[] demo =
        [
            ("Indomie Goreng Telur", FnbCategory.Makanan, 12_000, 7_000, 20), ("Indomie Kuah Telur", FnbCategory.Makanan, 12_000, 7_000, 15),
            ("Nasi Goreng", FnbCategory.Makanan, 18_000, 10_000, 8), ("Roti Bakar Cokelat", FnbCategory.Makanan, 10_000, 5_500, 10),
            ("Es Teh Manis", FnbCategory.Minuman, 5_000, 1_500, 30), ("Kopi Susu", FnbCategory.Minuman, 8_000, 3_500, 12),
            ("Es Jeruk", FnbCategory.Minuman, 7_000, 2_500, 0), ("Air Mineral", FnbCategory.Minuman, 4_000, 2_200, 24),
            ("Kentang Goreng", FnbCategory.Snack, 12_000, 6_000, 6), ("Chitato", FnbCategory.Snack, 8_000, 6_000, 2)
        ];
        foreach (var (name, cat, price, cost, _) in demo) db.Products.Add(new Product(name, cat, price, cost, Product.DefaultLowLimit, nowUtc));
        db.SaveChanges();
        foreach (var p in db.Products.ToList())
        {
            var stock = demo.Single(d => d.Item1 == p.Name).Item5;
            if (stock > 0) db.StockMovements.Add(new StockMovement(p, stock, StockMoveType.StockIn, nowUtc, null, note: "data contoh (Debug)"));
        }
        db.SaveChanges();
    }
#endif
}
