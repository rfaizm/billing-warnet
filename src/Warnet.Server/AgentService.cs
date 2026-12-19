using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Warnet.Contracts;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// Everything a customer PC can ask the server (the hub only forwards to here).
public sealed class AgentService(
    IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, SaleService sales,
    OpenPayments openPayments, WriteLock writeLock)
{
    public const int MaxWrongTries = 5;
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);

#if DEBUG
    // DEV ONLY: accepted only in Debug builds. Real pairing with a 6-digit code comes in Alur 11.
    public const string DevToken = "dev-agent-token";
#endif

    private static readonly PasswordHasher<GuestTicket> PinHasher = new();
    private readonly Dictionary<int, (int Fails, DateTimeOffset? Until)> _tries = []; // per PC

    // First message of a PC. Returns the PC id, or null when not allowed.
    public async Task<int?> HelloAsync(AgentHello hello)
    {
#if DEBUG
        if (hello.DevToken != DevToken) return null;
#else
        return null; // no real pairing yet (Alur 11)
#endif
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Pcs.Where(p => p.Number == hello.PcNumber).Select(p => (int?)p.Id).SingleOrDefaultAsync();
    }

    // Ticket login on the PC. Wrong code/PIN 5 times -> wait 60 s.
    public async Task<LoginResult> LoginTicketAsync(int pcId, string code, string pin)
    {
        var now = time.GetUtcNow();
        lock (_tries)
            if (_tries.TryGetValue(pcId, out var t) && t.Until > now)
                return Fail($"Terlalu banyak percobaan salah. Coba lagi dalam {(int)Math.Ceiling((t.Until.Value - now).TotalSeconds)} detik.");

        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var nowUtc = now.UtcDateTime;
        var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);

        if (await db.Sessions.AnyAsync(s => s.PcId == pcId && s.State != SessionState.Ended))
            return Fail("PC ini sedang dipakai.");

        var ticket = await db.GuestTickets.Where(x => x.Code == (code ?? "").Trim())
            .OrderByDescending(x => x.CreatedAtUtc).FirstOrDefaultAsync();
        if (ticket is null || PinHasher.VerifyHashedPassword(ticket, ticket.PinHash, (pin ?? "").Trim()) == PasswordVerificationResult.Failed)
        {
            db.AuditLogs.Add(new AuditLog(nowUtc, null, AuditActions.TicketLoginFailed, $"PC {pc.Number:00}, kode {code}"));
            await db.SaveChangesAsync();
            return Fail(CountWrongTry(pcId, now));
        }
        lock (_tries) _tries.Remove(pcId);

        if (ticket.ValidUntilUtc <= nowUtc)
            return Fail($"Tiket sudah hangus (berlaku s/d {Fmt.Short(ticket.ValidUntilUtc)}).");

        if (ticket.PcClassId != pc.PcClassId)
        {
            var names = await db.PcClasses.ToDictionaryAsync(c => c.Id, c => c.Name);
            return Fail($"Tiket ini untuk kelas {names[ticket.PcClassId]}. PC ini kelas {names[pc.PcClassId]}.");
        }

        var other = await db.Sessions.Where(s => s.TicketId == ticket.Id && s.State != SessionState.Ended)
            .Join(db.Pcs, s => s.PcId, p => p.Id, (s, p) => p.Number).FirstOrDefaultAsync();
        if (other != 0) return Fail($"Tiket sedang dipakai di PC {other:00}.");

        var batches = await db.HourBatches.Where(b => b.TicketId == ticket.Id && b.PcClassId == pc.PcClassId).ToListAsync();
        if (PcSession.MinutesLeft(batches, nowUtc) == 0)
            return Fail("Waktu tiket habis. Beli paket di operator.");

        db.Sessions.Add(PcSession.StartWithTicket(pcId, ticket.Id, nowUtc));
        db.AuditLogs.Add(new AuditLog(nowUtc, null, AuditActions.TicketLoginOk, $"PC {pc.Number:00}, tiket {ticket.Code}"));
        await db.SaveChangesAsync();
        return new LoginResult(true, null);
    }

    // "Keluar". Ticket: hours stay on the ticket. Operator-started: leftover hours are gone.
    public async Task LogoutAsync(int pcId)
    {
        await CancelPurchaseAsync(pcId);
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var session = await db.Sessions.SingleOrDefaultAsync(s => s.PcId == pcId && s.State != SessionState.Ended);
        if (session is null) return;
        var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
        session.End(await SaleService.BatchesOfAsync(db, session, pc.PcClassId), now);
        db.AuditLogs.Add(new AuditLog(now, null, AuditActions.PcLogout, $"PC {pc.Number:00}"));
        await db.SaveChangesAsync();
    }

    // Prices for the quick buttons of the hour picker (class of this PC).
    public async Task<List<HourPrice>> GetPricesAsync(int pcId)
    {
        var prices = await sales.PricesAsync(await ClassOfAsync(pcId));
        return HourInput.QuickHours.Select(h => new HourPrice(h, PackagePricing.PriceFor(prices, h), HourInput.IsPackage(h))).ToList();
    }

    public async Task<QuoteDto> QuoteAsync(int pcId, int hours)
    {
        var q = await sales.QuoteAsync(await ClassOfAsync(pcId), hours);
        return new QuoteDto(q.Hours, q.Price, q.Breakdown, q.ExpiresAtUtc, q.EndsToday, q.CheaperHint?.Hours, q.CheaperHint?.Price);
    }

    // "Tambah Waktu" on the PC: QRIS on the screen, or a cash order with a 4-digit code.
    public async Task<PurchaseResult> RequestPurchaseAsync(int pcId, PurchaseRequest req)
    {
        try
        {
            var now = time.GetUtcNow().UtcDateTime;
            await sales.QuoteAsync(await ClassOfAsync(pcId), req.Hours); // checks 1..30, rejects 100h

            var state = await GetStateAsync(pcId);
            if (state.Screen == PcScreen.Locked) return new PurchaseResult(false, "Login dulu.", null, null);
            if (state.PendingOrder is not null || state.OpenQris is not null)
                return new PurchaseResult(true, null, state.PendingOrder, state.OpenQris); // finish / cancel that one first

            if (req.Method == PayMethod.Qris)
            {
                var p = await sales.StartPcQrisAsync(pcId, req.Hours);
                return new PurchaseResult(true, null, null, new QrisDto(p.Id, p.QrString!, p.Amount, p.ExpiresAtUtc!.Value));
            }

            await using var db = await dbFactory.CreateDbContextAsync();
            var session = await db.Sessions.SingleAsync(s => s.PcId == pcId && s.State != SessionState.Ended);
            var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
            var quote = await sales.QuoteAsync(pc.PcClassId, req.Hours);
            var code = TicketCodes.NewOrderCode(c => db.PendingOrders.Any(o => o.Code == c && o.Status == OrderStatus.Pending));
            var order = new PendingOrder(code, pcId, session.Id, pc.PcClassId, req.Hours, quote.Price, now);
            db.PendingOrders.Add(order);
            db.AuditLogs.Add(new AuditLog(now, null, AuditActions.OrderCreated, $"PC {pc.Number:00}, pesanan {code}, {req.Hours} jam"));
            await db.SaveChangesAsync();
            return new PurchaseResult(true, null, ToDto(order), null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            return new PurchaseResult(false, ex.Message, null, null);
        }
    }

    // Close the QR / cancel the cash order. No income.
    public async Task CancelPurchaseAsync(int pcId)
    {
        var now = time.GetUtcNow().UtcDateTime;
        int? qrisId;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            foreach (var o in await db.PendingOrders.Where(o => o.PcId == pcId && o.Status == OrderStatus.Pending).ToListAsync())
            {
                o.Cancel();
                db.AuditLogs.Add(new AuditLog(now, null, AuditActions.OrderCancelled, $"pesanan {o.Code}"));
            }
            await db.SaveChangesAsync();
            qrisId = await OpenQrisIdAsync(db, pcId, now);
        }
        if (qrisId is { } id) await sales.CancelQrisAsync(id);
    }

#if DEBUG
    // DEV ONLY: "Simulasi bayar" on the PC.
    public async Task SimulateQrisPaidAsync(int pcId)
    {
        int? id;
        await using (var db = await dbFactory.CreateDbContextAsync())
            id = await OpenQrisIdAsync(db, pcId, time.GetUtcNow().UtcDateTime);
        if (id is { } paymentId) await sales.SimulateQrisPaidAsync(paymentId, "");
    }
#endif

    // Everything the PC needs to show. Sent every second.
    public async Task<PcStateDto> GetStateAsync(int pcId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
        var cls = await db.PcClasses.SingleAsync(c => c.Id == pc.PcClassId);
        var session = await db.Sessions.SingleOrDefaultAsync(s => s.PcId == pcId && s.State != SessionState.Ended);
        if (session is null)
            return new PcStateDto(pc.Number, cls.Name, PcScreen.Locked, 0, 0, false, null, null, null, null);

        var batches = await SaleService.BatchesOfAsync(db, session, pc.PcClassId);
        var ticket = session.TicketId is { } tid ? await db.GuestTickets.SingleAsync(t => t.Id == tid) : null;
        var order = await db.PendingOrders.Where(o => o.PcId == pcId && o.Status == OrderStatus.Pending && o.ExpiresAtUtc > now)
            .FirstOrDefaultAsync();
        var qrisId = await OpenQrisIdAsync(db, pcId, now);
        var qris = qrisId is { } q ? await db.Payments.SingleAsync(p => p.Id == q) : null;
        var grace = session.State == SessionState.Grace;

        return new PcStateDto(
            pc.Number, cls.Name,
            grace ? PcScreen.Grace : PcScreen.Playing,
            session.SecondsLeft(batches, now),
            session.GraceSecondsLeft(now),
            grace && (order is not null || qris is not null || openPayments.IsOpen(pcId)),
            ticket?.Code, ticket?.ValidUntilUtc,
            order is null ? null : ToDto(order),
            qris is null ? null : new QrisDto(qris.Id, qris.QrString!, qris.Amount, qris.ExpiresAtUtc!.Value));
    }

    // PCs whose grace must wait: open cash order or open QRIS on the PC.
    public static async Task<HashSet<int>> PcsWaitingForPaymentAsync(WarnetDbContext db, DateTime nowUtc)
    {
        var orders = await db.PendingOrders.Where(o => o.Status == OrderStatus.Pending && o.ExpiresAtUtc > nowUtc)
            .Select(o => o.PcId).ToListAsync();
        var qris = await db.Payments.Where(p => p.Status == PaymentStatus.Pending && p.Method == PaymentMethod.Qris
                && p.PcId != null && p.ExpiresAtUtc > nowUtc)
            .Select(p => p.PcId!.Value).ToListAsync();
        return [.. orders, .. qris];
    }

    private static Task<int?> OpenQrisIdAsync(WarnetDbContext db, int pcId, DateTime nowUtc) =>
        db.Payments.Where(p => p.PcId == pcId && p.Kind == SaleKind.AddToSession && p.Method == PaymentMethod.Qris
                && p.Status == PaymentStatus.Pending && p.ExpiresAtUtc > nowUtc)
            .OrderByDescending(p => p.Id).Select(p => (int?)p.Id).FirstOrDefaultAsync();

    private async Task<int> ClassOfAsync(int pcId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Pcs.Where(p => p.Id == pcId).Select(p => p.PcClassId).SingleAsync();
    }

    private string CountWrongTry(int pcId, DateTimeOffset now)
    {
        lock (_tries)
        {
            var fails = (_tries.TryGetValue(pcId, out var t) ? t.Fails : 0) + 1;
            if (fails >= MaxWrongTries)
            {
                _tries[pcId] = (0, now + Cooldown);
                return $"Kode atau PIN salah ({MaxWrongTries}/{MaxWrongTries}). Tunggu {Cooldown.TotalSeconds:0} detik.";
            }
            _tries[pcId] = (fails, null);
            return $"Kode atau PIN salah ({fails}/{MaxWrongTries}).";
        }
    }

    private static LoginResult Fail(string error) => new(false, error);

    private static PendingOrderDto ToDto(PendingOrder o) => new(o.Code, o.Hours, o.Amount, o.ExpiresAtUtc);
}
