using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Warnet.Core;

namespace Warnet.Server.Tests;

// Alur 8: POS F&B, stock, food orders from PCs.
public class FoodTests
{
    private const int Regular = 1, Pc07 = 7;

    private static int Stock(TestDb t, int productId) { using var db = t.Db(); return db.Products.Single(p => p.Id == productId).Stock; }
    private static async Task<int> AvailableAsync(TestDb t, int productId) => (await t.Food.MenuAsync()).Single(m => m.ProductId == productId).Available;
    private static DateOnly Today(TestDb t) => DateOnly.FromDateTime(Fmt.ToJakarta(t.Time.GetUtcNow().UtcDateTime));

    // Guest session on PC 07 (for PC orders).
    private static async Task<OperatorSession> ShiftWithPc07Async(TestDb t)
    {
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, Regular, 1, PcId: Pc07), 8_000);
        return op;
    }

    [Fact]
    public async Task Cash_sale_cuts_stock_counts_as_FnB_cash_and_keeps_the_cost_of_that_moment()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var mie = t.AddProduct("Indomie Goreng Telur", 12_000, 7_000, 20);

        var r = await t.Food.PayCashAsync(op, [new CartLine(mie, 2)], null, "pedas", 50_000);

        Assert.Equal(("P001", 24_000L, 26_000L, FoodStatus.PickedUp), (r.Order.No, r.Order.Total, r.Change, r.Order.Status));
        Assert.Equal(18, Stock(t, mie));
        var n = await t.Tx.NumbersAsync(op.Shift!.Id);
        Assert.Equal((24_000L, 124_000L), (n.FnbCash, n.Expected));

        t.Gate.Open(StockService.ProductArea);
        await t.Stock.SaveProductAsync(op, mie, "Indomie Goreng Telur", FnbCategory.Makanan, 13_000, 9_000, 5);   // new cost later
        var laba = await new ReportService(t.Factory, t.Tx).FnbProfitAsync(Today(t));
        Assert.Equal((24_000L, 14_000L, 10_000L), (laba.Sales, laba.Cost, laba.Profit));   // cost 7.000 of the sale moment
    }

    [Fact]
    public async Task More_than_available_or_inactive_or_too_little_money_is_refused()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var chitato = t.AddProduct("Chitato", 8_000, 6_000, 2, FnbCategory.Snack);

        Assert.Equal("Stok Chitato tinggal 2.", (await Assert.ThrowsAsync<InvalidOperationException>(() => t.Food.PayCashAsync(op, [new CartLine(chitato, 3)], null, null, 50_000))).Message);
        Assert.Equal("Uang kurang Rp1.000.", (await Assert.ThrowsAsync<InvalidOperationException>(() => t.Food.PayCashAsync(op, [new CartLine(chitato, 1)], null, null, 7_000))).Message);
        t.Gate.Open(StockService.ProductArea);
        await t.Stock.SetActiveAsync(op, chitato, false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Food.PayCashAsync(op, [new CartLine(chitato, 1)], null, null, 8_000));
        Assert.DoesNotContain(await t.Food.MenuAsync(), m => m.ProductId == chitato);
    }

    [Fact]
    public async Task QRIS_holds_the_stock_until_paid_cancelled_or_expired()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var kopi = t.AddProduct("Kopi Susu", 8_000, 3_500, 1, FnbCategory.Minuman);

        var (_, p1) = await t.Food.StartQrisAsync(op, [new CartLine(kopi, 1)], null, null);
        Assert.Equal(0, await AvailableAsync(t, kopi));
        Assert.Equal("Stok Kopi Susu tinggal 0.", (await Assert.ThrowsAsync<InvalidOperationException>(() => t.Food.PayCashAsync(op, [new CartLine(kopi, 1)], null, null, 8_000))).Message);

        await t.Sales.CancelQrisAsync(p1.Id);   // Batalkan / Ganti ke Tunai
        Assert.Equal(1, await AvailableAsync(t, kopi));

        await t.Food.StartQrisAsync(op, [new CartLine(kopi, 1)], null, null);
        t.Time.Advance(TimeSpan.FromMinutes(11));   // QR expired: the hold ends by itself (also after an app restart)
        Assert.Equal(1, await AvailableAsync(t, kopi));
        Assert.Equal(1, Stock(t, kopi));
    }

    [Fact]
    public async Task Two_buyers_at_the_same_time_never_both_get_the_last_item()
    {
        for (var round = 0; round < 5; round++)
        {
            using var t = new TestDb();
            var op = await t.BudiOnShiftAsync();
            var roti = t.AddProduct("Roti Bakar Cokelat", 10_000, 5_500, 1);
            var tries = await Task.WhenAll(
                Task.Run(async () => { try { await t.Food.PayCashAsync(op, [new CartLine(roti, 1)], null, null, 10_000); return true; } catch (InvalidOperationException) { return false; } }),
                Task.Run(async () => { try { await t.Food.PayCashAsync(op, [new CartLine(roti, 1)], null, null, 10_000); return true; } catch (InvalidOperationException) { return false; } }));
            // (QRIS hold vs cash: QRIS_holds_the_stock_until_paid_cancelled_or_expired. The test DB shares one in-memory connection,
            //  so only work that goes through the write lock can run in parallel here.)
            Assert.Equal(1, tries.Count(ok => ok));
            Assert.True(Stock(t, roti) >= 0);
        }
    }

    [Fact]
    public async Task A_repeated_payment_notice_makes_one_order_and_cuts_stock_once()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var teh = t.AddProduct("Es Teh Manis", 5_000, 1_500, 10, FnbCategory.Minuman);
        var (_, p) = await t.Food.StartQrisAsync(op, [new CartLine(teh, 3)], null, null);

        await t.Sales.SimulateQrisPaidAsync(p.Id, "");
        await t.Sales.SimulateQrisPaidAsync(p.Id, "");

        Assert.Equal(7, Stock(t, teh));
        using var db = t.Db();
        Assert.Single(db.FoodOrders.Where(o => o.No != null));
        Assert.Single(db.LedgerEntries.Where(l => l.RefType == "FoodOrder"));
        Assert.Equal(LedgerSource.FnbQris, db.LedgerEntries.Single(l => l.RefType == "FoodOrder").Source);
    }

    [Fact]
    public async Task Paid_after_the_hold_expired_and_the_stock_was_sold_is_kept_and_flagged()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var kentang = t.AddProduct("Kentang Goreng", 12_000, 6_000, 1, FnbCategory.Snack);
        var (_, late) = await t.Food.StartQrisAsync(op, [new CartLine(kentang, 1)], null, null);
        t.Time.Advance(TimeSpan.FromMinutes(11));
        await t.Food.PayCashAsync(op, [new CartLine(kentang, 1)], null, null, 12_000);   // someone else took it

        await t.Sales.SimulateQrisPaidAsync(late.Id, "");   // the late payment arrives anyway

        var order = (await t.Food.ResultAsync(late.Id)).Order;
        Assert.True(order.StockShort);
        Assert.Equal("P002", order.No);
        Assert.Equal(0, Stock(t, kentang));   // never below zero
    }

    [Fact]
    public async Task Void_of_a_counter_order_returns_the_stock_and_PC_orders_cannot_be_voided()
    {
        using var t = new TestDb();
        var op = await ShiftWithPc07Async(t);
        var nasi = t.AddProduct("Nasi Goreng", 18_000, 10_000, 8);
        var r = await t.Food.PayCashAsync(op, [new CartLine(nasi, 2)], Pc07, null, 36_000);
        Assert.Single(await t.Food.ListAsync(activeOnly: true));

        var line = (await t.Tx.ListAsync(op.Shift!.Id)).First(x => x.Description.StartsWith("F&B"));
        Assert.Contains((await t.Tx.PreviewVoidAsync(line.Id)).Effects, e => e.Contains("Sesuaikan"));
        await t.Tx.VoidAsync(op, line.Id, VoidReasons.CustomerCancelled, null, TestDb.Pin);

        Assert.Equal(8, Stock(t, nasi));
        Assert.Empty(await t.Food.ListAsync(activeOnly: true));
        Assert.Equal(0, (await t.Tx.NumbersAsync(op.Shift.Id)).FnbCash);

        // PC order (M): refused in Transaksi
        var p = await t.Food.StartPcQrisAsync(Pc07, [new CartLine(nasi, 1)], null);
        await t.Sales.SimulateQrisPaidAsync(p.Id, "");
        var pcLine = (await t.Tx.ListAsync(op.Shift.Id)).First(x => x.Description.StartsWith("F&B M001"));
        Assert.Contains("Tidak bisa disajikan", (await t.Tx.PreviewVoidAsync(pcLine.Id)).Refused);
    }

    [Fact]
    public async Task Not_served_gives_cash_back_in_the_open_shift_and_keeps_the_stock_out()
    {
        using var t = new TestDb();
        var op = await ShiftWithPc07Async(t);
        var mie = t.AddProduct("Indomie Kuah Telur", 12_000, 7_000, 15);
        var p = await t.Food.StartPcQrisAsync(Pc07, [new CartLine(mie, 1)], "tanpa sayur");
        Assert.Equal(Pc07, p.PcId);   // the PC is told by the server, not by the PC
        await t.Sales.SimulateQrisPaidAsync(p.Id, "");
        var order = (await t.Food.ListAsync(activeOnly: true)).Single();
        Assert.Equal(("M001", "PC 07", 12_000L), (order.No, order.Destination, order.Total));
        var before = (await t.Tx.NumbersAsync(op.Shift!.Id)).Expected;

        await t.Food.NotServedAsync(op, order.Id, "Stok habis", null);

        Assert.Equal(before - 12_000, (await t.Tx.NumbersAsync(op.Shift.Id)).Expected);
        Assert.Equal(14, Stock(t, mie));   // NOT returned automatically
        Assert.Contains((await t.Tx.ListAsync(op.Shift.Id)), x => x.IsRefund && x.Description.Contains("M001"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Food.NotServedAsync(op, order.Id, "Stok habis", null));   // only once
        Assert.Equal(0, (await new ReportService(t.Factory, t.Tx).FnbProfitAsync(Today(t))).Sales);   // not in Laba F&B
    }

    [Fact]
    public async Task Order_list_search_by_number_or_PC()
    {
        using var t = new TestDb();
        var op = await ShiftWithPc07Async(t);
        var teh = t.AddProduct("Es Teh Manis", 5_000, 1_500, 10, FnbCategory.Minuman);
        await t.Food.PayCashAsync(op, [new CartLine(teh, 1)], Pc07, null, 5_000);
        foreach (var s in new[] { "7", "07", "PC 7", "pc07", "P001" }) Assert.Single(await t.Food.ListAsync(true, s));
        Assert.Empty(await t.Food.ListAsync(true, "8"));
        await t.Food.AdvanceAsync(op, (await t.Food.ListAsync(true)).Single().Id);
        Assert.Equal(FoodStatus.Cooking, (await t.Food.ListAsync(true)).Single().Status);
    }

    [Fact]
    public async Task PC_cannot_order_without_an_active_session()
    {
        using var t = new TestDb();
        await t.BudiOnShiftAsync();
        var teh = t.AddProduct("Es Teh Manis", 5_000, 1_500, 10, FnbCategory.Minuman);
        Assert.Equal("Pesan makanan hanya saat PC sedang dipakai.", await t.Food.PcBlockedAsync(Pc07));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Food.StartPcQrisAsync(Pc07, [new CartLine(teh, 1)], null));
    }

    [Fact]
    public async Task Stock_in_and_adjust_rules()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var air = t.AddProduct("Air Mineral", 4_000, 2_200, 20, FnbCategory.Minuman);

        Assert.Equal(30, (await t.Stock.StockInAsync(op, air, 10)).Stock);
        t.Gate.Open(StockService.ProductArea);
        await t.Stock.StockInAsync(op, air, 5);   // quantity only, also in owner mode
        Assert.Equal(2_200, (await t.Stock.ProductsAsync()).Single().Cost);   // cost only changes in Produk & harga

        Assert.Contains("sama", (await Assert.ThrowsAsync<InvalidOperationException>(() => t.Stock.AdjustAsync(op, air, 35, "Rusak", null))).Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Stock.AdjustAsync(op, air, 33, null, null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Stock.AdjustAsync(op, air, 33, "Lainnya", "x"));
        Assert.Equal(33, (await t.Stock.AdjustAsync(op, air, 33, "Rusak", null)).Stock);

        await t.Food.StartQrisAsync(op, [new CartLine(air, 5)], null, null);
        Assert.Contains("ditahan", (await Assert.ThrowsAsync<InvalidOperationException>(() => t.Stock.AdjustAsync(op, air, 4, "Salah hitung", null))).Message);

        var history = await t.Stock.HistoryAsync("Rusak");
        Assert.Equal((-2, "Penyesuaian", "Budi"), (history.Single().Qty, history.Single().Type, history.Single().Operator));
    }

    [Fact]
    public async Task Products_and_cost_are_owner_only_in_the_service_too()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Stock.ProductsAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Stock.SaveProductAsync(op, null, "Teh Botol", FnbCategory.Minuman, 6_000, 4_000, 5));

        t.Gate.Open(StockService.ProductArea);
        Assert.Null(await t.Stock.SaveProductAsync(op, null, "Teh Botol", FnbCategory.Minuman, 6_000, 4_000, 5));
        Assert.NotNull(await t.Stock.SaveProductAsync(op, null, "Rugi", FnbCategory.Snack, 5_000, 5_000, 5));   // warning, still saved
        Assert.Contains("sudah dipakai", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            t.Stock.SaveProductAsync(op, null, "TEH BOTOL", FnbCategory.Minuman, 6_000, 4_000, 5))).Message);
        Assert.All(await t.Stock.ProductsAsync(), p => Assert.Equal(0, p.Stock));   // new products start at 0

        var teh = (await t.Stock.ProductsAsync()).Single(p => p.Name == "Teh Botol").Id;
        await t.Stock.StockInAsync(op, teh, 3);
        await t.Food.StartQrisAsync(op, [new CartLine(teh, 1)], null, null);
        Assert.Contains("ditahan", (await Assert.ThrowsAsync<InvalidOperationException>(() => t.Stock.SetActiveAsync(op, teh, false))).Message);

        t.Gate.Lock();
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Stock.SetActiveAsync(op, teh, false));
    }

    [Fact]
    public async Task Photos_are_checked_by_content_resized_and_never_use_the_user_file_name()
    {
        using var t = new TestDb();
        Assert.Throws<InvalidOperationException>(() => t.Photos.Save("<script>not an image</script>"u8.ToArray()));
        Assert.Throws<InvalidOperationException>(() => t.Photos.Save(new byte[PhotoStore.MaxBytes + 1]));

        using var big = new SKBitmap(1600, 900);
        using var canvas = new SKCanvas(big);
        canvas.Clear(SKColors.Orange);
        var png = SKImage.FromBitmap(big).Encode(SKEncodedImageFormat.Png, 100).ToArray();
        var name = t.Photos.Save(png);

        Assert.Matches("^[0-9a-f]{32}\\.jpg$", name);
        using var saved = SKBitmap.Decode(t.Photos.PathOf(name));
        Assert.Equal((480, 270), (saved.Width, saved.Height));
        Assert.Null(t.Photos.PathOf("..\\..\\warnet.db"));
        Assert.Equal($"/photos/{name}", t.Photos.Url(name));
        Assert.Equal($"/photos/t/{name}", t.Photos.Url(name, thumb: true));
        using var thumb = SKBitmap.Decode(t.Photos.ThumbPathOf(name));
        Assert.Equal((PhotoStore.ThumbSide, 72), (thumb.Width, thumb.Height));   // small copy made at upload, same shape
        File.Delete(t.Photos.ThumbPathOf(name)!);
        Assert.NotNull(t.Photos.ThumbPathOf(name));   // older photos without a small copy get one on first use
    }

    [Fact]
    public async Task Excel_has_the_Laba_FnB_sheet()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var mie = t.AddProduct("Indomie Goreng Telur", 12_000, 7_000, 20);
        await t.Food.PayCashAsync(op, [new CartLine(mie, 1)], null, null, 12_000);
        var folder = Path.Combine(Path.GetTempPath(), "warnet-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var wb = new XLWorkbook(await new ReportService(t.Factory, t.Tx).ExportExcelAsync(Today(t), folder));
            var ws = wb.Worksheet("Laba F&B");
            Assert.Equal("Indomie Goreng Telur", ws.Cell(5, 1).GetString());
            Assert.Equal(5_000, ws.Cell(5, 5).GetValue<long>());
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task Customer_PC_orders_with_QRIS_sees_the_status_and_grace_waits_for_the_food_QR()
    {
        using var t = new TestDb();
        var nasi = t.AddProduct("Nasi Goreng", 18_000, 10_000, 8);
        Assert.False((await t.Agents.FoodMenuAsync(Pc07)).Enabled);   // no shift yet
        var op = await ShiftWithPc07Async(t);

        var menu = await t.Agents.FoodMenuAsync(Pc07);
        Assert.True(menu.Enabled, menu.Reason);
        Assert.DoesNotContain(typeof(Contracts.FoodMenuItemDto).GetProperties(), p => p.Name.Contains("Cost"));   // never the cost price
        var r = await t.Agents.OrderFoodAsync(Pc07, new Contracts.FoodOrderRequest([new(nasi, 2)], "pedas"));
        Assert.True(r.Ok, r.Error);
        Assert.Equal(36_000, r.Qris!.Amount);   // price from the server
        Assert.Equal(r.Qris.PaymentId, (await t.Agents.GetStateAsync(Pc07)).FoodQris!.PaymentId);
        using (var db = t.Db()) Assert.Contains(Pc07, await AgentService.PcsWaitingForPaymentAsync(db, t.Time.GetUtcNow().UtcDateTime));

        await t.Agents.SimulateFoodPaidAsync(Pc07);
        var state = await t.Agents.GetStateAsync(Pc07);
        Assert.Null(state.FoodQris);
        Assert.Equal(("M001", "Baru", false), (state.Food!.No, state.Food.Status, state.Food.Done));
    }

    // Faiz (24 Des): "Tidak bisa disajikan" is NOT income any more. Drawer: cash order net 0, QRIS order −29.000.
    [Fact]
    public async Task Unserved_cash_order_is_not_income_and_the_drawer_nets_to_zero()
    {
        using var t = new TestDb();
        var op = await ShiftWithPc07Async(t);   // Rp100.000 opening + 8.000 session
        var paket = t.AddProduct("Paket Nasi Ayam", 29_000, 15_000, 5);
        var before = await t.Tx.NumbersAsync(op.Shift!.Id);
        var r = await t.Food.PayCashAsync(op, [new CartLine(paket, 1)], Pc07, null, 29_000);

        await t.Food.NotServedAsync(op, r.Order.Id, "Barang rusak", null);

        var n = await t.Tx.NumbersAsync(op.Shift.Id);
        Assert.Equal((before.Expected, before.Total, 0L), (n.Expected, n.Total, n.FnbCash));
        var row = (await t.Tx.ListAsync(op.Shift.Id)).Single(x => x.Description.Contains(r.Order.No!));
        Assert.Equal((VoidReasons.NotServedPrefix, "Barang rusak"), (row.Void!.Reason, row.Void.Note));   // still visible, marked
        var daily = await new ReportService(t.Factory, t.Tx).DailyAsync(Today(t));
        Assert.Equal(0, daily.Fnb);
    }

    [Fact]
    public async Task Unserved_QRIS_order_is_not_income_and_the_cash_back_lowers_the_drawer()
    {
        using var t = new TestDb();
        var op = await ShiftWithPc07Async(t);
        var paket = t.AddProduct("Paket Nasi Ayam", 29_000, 15_000, 5);
        var before = await t.Tx.NumbersAsync(op.Shift!.Id);
        var p = await t.Food.StartPcQrisAsync(Pc07, [new CartLine(paket, 1)], null);
        await t.Sales.SimulateQrisPaidAsync(p.Id, "");

        await t.Food.NotServedAsync(op, (await t.Food.ListAsync(true)).Single().Id, "Stok habis", null);

        var n = await t.Tx.NumbersAsync(op.Shift.Id);
        Assert.Equal((before.Expected - 29_000, before.Total, 0L, 29_000L), (n.Expected, n.Total, n.FnbQris, n.CashOut));
        var rows = await t.Tx.ListAsync(op.Shift.Id);
        Assert.Contains(rows, x => x.IsRefund && x.Description.Contains("tidak disajikan"));
        Assert.Contains(rows, x => x.Void?.Reason == VoidReasons.NotServedPrefix);
    }

    [Fact]
    public async Task Unserved_order_from_a_closed_shift_leaves_that_shift_as_saved_and_lowers_today()
    {
        using var t = new TestDb();
        var budi = await ShiftWithPc07Async(t);
        var paket = t.AddProduct("Paket Nasi Ayam", 29_000, 15_000, 5);
        var r = await t.Food.PayCashAsync(budi, [new CartLine(paket, 1)], Pc07, null, 29_000);
        var closed = await t.ShiftClose.CloseAsync(budi, 137_000, null);   // 100.000 + 8.000 + 29.000
        var reports = new ReportService(t.Factory, t.Tx);
        var budiBefore = (await reports.ShiftsAsync(Today(t))).Single();

        var andi = new OperatorSession(t.Time);
        var a = (await t.Operators.LoginAsync("andi", "1234"))!;
        andi.SignIn(a, (await t.Shifts.OpenAsync(a.Id, 137_000, zeroConfirmed: false)).Shift!);
        await t.Food.NotServedAsync(andi, r.Order.Id, "Barang rusak", null);

        var shifts = await reports.ShiftsAsync(Today(t));
        Assert.Equal(budiBefore, shifts.Single(s => s.OperatorName == "Budi"));            // closed shift unchanged
        var n = await t.Tx.NumbersAsync(andi.Shift!.Id);
        Assert.Equal((137_000L - 29_000, -29_000L, 29_000L), (n.Expected, n.Total, n.FnbRefund));   // today's drawer and income
        Assert.Equal(0, closed.Difference);
        var daily = await reports.DailyAsync(Today(t));
        Assert.Equal((0L, 8_000L), (daily.Fnb, daily.Total));                               // the day nets to zero F&B
        Assert.Contains(ShiftCloseService.ReportLines(await t.ShiftClose.CloseAsync(andi, 108_000, null)), l => l.StartsWith("F&B kembali"));
    }

    [Fact]
    public async Task FnB_income_minus_cost_matches_Laba_FnB()
    {
        using var t = new TestDb();
        var op = await ShiftWithPc07Async(t);
        var paket = t.AddProduct("Paket Nasi Ayam", 29_000, 15_000, 10);
        var teh = t.AddProduct("Es Teh Manis", 5_000, 1_500, 10, FnbCategory.Minuman);
        await t.Food.PayCashAsync(op, [new CartLine(paket, 2), new CartLine(teh, 1)], null, null, 63_000);   // served
        var unserved = await t.Food.PayCashAsync(op, [new CartLine(paket, 1)], Pc07, null, 29_000);
        await t.Food.NotServedAsync(op, unserved.Order.Id, "Stok habis", null);
        var voided = await t.Food.PayCashAsync(op, [new CartLine(teh, 2)], null, null, 10_000);
        var line = (await t.Tx.ListAsync(op.Shift!.Id)).Single(x => x.Description.Contains(voided.Order.No!));
        await t.Tx.VoidAsync(op, line.Id, VoidReasons.CustomerCancelled, null, TestDb.Pin);

        var reports = new ReportService(t.Factory, t.Tx);
        var laba = await reports.FnbProfitAsync(Today(t));
        var daily = await reports.DailyAsync(Today(t));
        Assert.Equal(63_000, daily.Fnb);
        Assert.Equal(laba.Sales, daily.Fnb);
        Assert.Equal(63_000 - 31_500, laba.Profit);
    }
}