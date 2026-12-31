using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// What is sold. Member sales: MemberId (MemberBuy) or Username + Password / PasswordHash (MemberRegister).
// The plain Password is only used to make the hash, never stored.
public sealed record SaleRequest(SaleKind Kind, int PcClassId, int Hours, int? PcId = null, int? SessionId = null,
    int? MemberId = null, string? Username = null, string? Password = null, string? PasswordHash = null);

// Price and validity shown BEFORE paying.
public sealed record SaleQuote(int Hours, long Price, string Breakdown, DateTime ExpiresAtUtc, bool EndsToday, (int Hours, long Price)? CheaperHint);

// After payment. Ticket is only filled for a guest ticket (it has the PIN: show / print it now, it is not stored).
public sealed record SaleResult(Payment Payment, TicketDocument? Ticket);

public sealed record SaleLine(DateTime AtUtc, string Description, LedgerSource Source, long Amount);
public sealed record ShiftSales(IReadOnlyList<SaleLine> Lines, long CashTotal, long QrisTotal);

// Selling hours: price, cash / QRIS payment, then make the ticket or add the hours.
// Every sale = Payment + LedgerEntry (operator + shift) + AuditLog.
public sealed class SaleService(
    IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, MidtransClient midtrans, WriteLock writeLock,
    HeartbeatMonitor? heartbeats = null, InternetMonitor? internet = null, SettingsService? settings = null)
{
    private static readonly PasswordHasher<GuestTicket> PinHasher = new();
    private static readonly PasswordHasher<Member> MemberHasher = new();

    public static string HashMemberPassword(string password) => MemberHasher.HashPassword(null!, password);
    public static bool MemberPasswordMatches(Member m, string password) =>
        MemberHasher.VerifyHashedPassword(m, m.PasswordHash, password ?? "") != PasswordVerificationResult.Failed;

    public bool QrisReady => midtrans.IsConfigured;

#if DEBUG
    public const bool IsDebug = true;
#else
    public const bool IsDebug = false;
#endif
    // QRIS can be used: real keys (or a Debug build: fake QR + "Simulasi bayar") AND the internet works (Alur 10).
    public bool QrisAvailable => (midtrans.IsConfigured || IsDebug) && InternetOnline;
    public bool InternetOnline => internet?.Online ?? true;

    public const string QrisOffText = "QRIS tidak tersedia. Pakai tunai.";
    // Alur 11: the reason under the disabled QRIS button (no key yet vs internet down).
    public string QrisOffReason => !midtrans.IsConfigured && !IsDebug ? "QRIS belum diatur (owner: Pengaturan → QRIS). Pakai tunai." : QrisOffText;
    public const string PaymentCheckText = "Pembayaran sedang dicek, jangan bayar dua kali.";

    // Midtrans order_id, unique per charge: payment numbers restart in every new database (and after restoring an
    // older backup), so a random end keeps Midtrans from refusing a "duplicate" or answering about an older order.
    // "WRN-20261231-5-k3f9qz" (letters, digits, dashes; far below Midtrans' 50 characters). Old ids still work.
    public static string NewOrderId(DateTime nowUtc, int paymentId)
    {
        const string chars = "abcdefghijkmnpqrstuvwxyz23456789";
        var tail = new string(Enumerable.Range(0, 6).Select(_ => chars[System.Security.Cryptography.RandomNumberGenerator.GetInt32(chars.Length)]).ToArray());
        return $"WRN-{Fmt.ToJakarta(nowUtc):yyyyMMdd}-{paymentId}-{tail}";
    }

    // ===== Midtrans sandbox ("Uji coba") only: the QR picture link for the Midtrans QRIS simulator =====
    // Kept in memory only (never in the database or a log); never in mode Asli.
    public sealed record TestQr(int PaymentId, int? PcId, long Amount, string Url, DateTime ExpiresAtUtc);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, TestQr> _testQrs = new();
    public bool SandboxQris => midtrans.IsConfigured && !midtrans.Options.IsProduction;
    public string? TestQrUrl(int paymentId) => SandboxQris && _testQrs.TryGetValue(paymentId, out var q) ? q.Url : null;
    public IReadOnlyList<TestQr> OpenTestQrs() => SandboxQris
        ? _testQrs.Values.Where(q => q.ExpiresAtUtc > time.GetUtcNow().UtcDateTime).OrderBy(q => q.PaymentId).ToList() : [];
    public void ForgetTestQr(int paymentId) => _testQrs.TryRemove(paymentId, out _);

    // The last answer from Midtrans per open QRIS (for the screen: never silent). Memory only, never the key.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, MidtransCheck> _lastChecks = new();
    public MidtransCheck? LastCheck(int paymentId) => _lastChecks.TryGetValue(paymentId, out var c) ? c : null;

    // QRIS closed here (cancelled / expired) in the last 24 h that Midtrans nevertheless reports as PAID (trusted answer).
    // Never completed automatically (the customer may have left): shown on the Dashboard for the cashier to settle.
    public sealed record PaidAfterClose(int PaymentId, string OrderId, long Amount, int? PcId);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, PaidAfterClose> _paidAfterClose = new();
    public IReadOnlyList<PaidAfterClose> PaidAfterCloseList() => [.. _paidAfterClose.Values.OrderBy(p => p.PaymentId)];

    public async Task RecheckClosedQrisAsync(CancellationToken ct = default)
    {
        if (!midtrans.IsConfigured || !InternetOnline) return;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var since = time.GetUtcNow().UtcDateTime.AddHours(-24);
        var closed = await db.Payments.Where(p => p.Method == PaymentMethod.Qris && p.CreatedAtUtc > since && p.OrderId != null
                && (p.Status == PaymentStatus.Cancelled || p.Status == PaymentStatus.Expired))
            .Select(p => new { p.Id, p.OrderId, p.Amount, p.PcId }).ToListAsync(ct);
        foreach (var p in closed.Where(p => !p.OrderId!.StartsWith("DEV-")))
        {
            try
            {
                var check = await midtrans.CheckAsync(p.OrderId!, p.Amount, ct);
                if (check.Status != PaymentStatus.Paid || _paidAfterClose.ContainsKey(p.Id)) continue;
                _paidAfterClose[p.Id] = new PaidAfterClose(p.Id, p.OrderId!, p.Amount, p.PcId);
                db.AuditLogs.Add(new AuditLog(time.GetUtcNow().UtcDateTime, null, AuditActions.PaymentNotPaid,
                    $"{p.OrderId} DIBAYAR di Midtrans setelah ditutup di kasir ({Fmt.Rp(p.Amount)})"));
                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException) { }
        }
    }

    private void KeepTestQr(Payment payment, QrisCharge charge, DateTime expiresAtUtc)
    {
        if (SandboxQris && charge.ImageUrl is { } url) _testQrs[payment.Id] = new TestQr(payment.Id, payment.PcId, payment.Amount, url, expiresAtUtc);
    }

    private void NeedQris()
    {
        if (!QrisAvailable) throw new InvalidOperationException(QrisOffText);
    }

    // Alur 8: a Pending payment already saved (with its food order and stock hold) gets its QR code now.
    public async Task<Payment> AttachQrisAsync(int paymentId)
    {
        NeedQris();
        await using var db = await dbFactory.CreateDbContextAsync();
        var payment = await db.Payments.SingleAsync(p => p.Id == paymentId);
        var now = time.GetUtcNow().UtcDateTime;
#if DEBUG
        if (!midtrans.IsConfigured)
        {
            payment.SetQris($"DEV-{payment.Id}", "DEV-QRIS-TIDAK-BISA-DIBAYAR", now.AddMinutes(10));
            await db.SaveChangesAsync();
            return payment;
        }
#endif
        var orderId = NewOrderId(now, payment.Id);
        payment.SetOrderId(orderId);
        try
        {
            var qr = await midtrans.CreateQrisAsync(orderId, payment.Amount);
            payment.SetQris(orderId, qr.QrString, now.AddMinutes(10));
            KeepTestQr(payment, qr, now.AddMinutes(10));
        }
        catch
        {
            payment.MarkNotPaid(PaymentStatus.Failed);   // the stock hold ends with it
            await db.SaveChangesAsync();
            throw;
        }
        await db.SaveChangesAsync();
        return payment;
    }

    // Prices of the packages of a class ("hours -> price"). Members also get the 100 h package.
    public async Task<IReadOnlyDictionary<int, long>> PricesAsync(int pcClassId, bool forMember = false)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Packages
            .Where(p => p.PcClassId == pcClassId && p.Active && (forMember || !p.MemberOnly))
            .ToDictionaryAsync(p => p.Hours, p => p.Price);
    }

    // Guests: 1..30 h. Members: 1..30 h or the 100 h package.
    public async Task<SaleQuote> QuoteAsync(int pcClassId, int hours, bool forMember = false)
    {
        CheckHours(forMember ? SaleKind.MemberBuy : SaleKind.GuestTicket, hours);
        var prices = await PricesAsync(pcClassId, forMember);
        var now = time.GetUtcNow().UtcDateTime;
        var big = hours == PackagePricing.MemberOnlyHours;
        return new SaleQuote(
            hours,
            PackagePricing.PriceForPurchase(prices, hours),
            PackagePricing.DescribePurchase(hours, prices.Keys),
            PackageValidity.ForPurchaseUtc(hours, now, prices.Keys, await ValidityAsync()),
            !big && PackagePricing.BiggestPackageHours(hours, prices.Keys) == 1,
            big ? null : PackagePricing.CheaperBiggerPackage(prices, hours));
    }

    private async Task<IReadOnlyDictionary<int, int>> ValidityAsync() => settings is null ? PriceRules.DefaultValidity : await settings.ValidityAsync();

    // Username free? Not used by a member, and not reserved by an open registration (cash order or QRIS).
    public static async Task<bool> UsernameTakenAsync(WarnetDbContext db, string username, DateTime nowUtc)
    {
        var name = MemberRules.Normalize(username);
        return await db.Members.AnyAsync(m => m.Username == name)
            || await db.PendingOrders.AnyAsync(o => o.Username == name && o.Status == OrderStatus.Pending && o.ExpiresAtUtc > nowUtc)
            || await db.Payments.AnyAsync(p => p.Username == name && p.Kind == SaleKind.MemberRegister
                && p.Status == PaymentStatus.Pending && (p.ExpiresAtUtc == null || p.ExpiresAtUtc > nowUtc));
    }

    // Cash: money received now, sale done right away.
    public async Task<SaleResult> PayCashAsync(OperatorSession op, SaleRequest req, long cashReceived)
    {
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();

        var payment = await NewPaymentAsync(db, op, req, PaymentMethod.Cash);
        payment.SetCashReceived(cashReceived);
        db.Payments.Add(payment);
        await db.SaveChangesAsync();

        var result = await FulfilAsync(db, payment, op.Operator!.DisplayName);
        await tx.CommitAsync();
        Paid?.Invoke(payment);
        return result;
    }

    // Raised after a payment is completed (screens and the PC agent update).
    public event Action<Payment>? Paid;

    // QRIS: make a Pending payment and ask Midtrans for the QR code.
    public async Task<Payment> StartQrisAsync(OperatorSession op, SaleRequest req)
    {
        NeedQris();
        await using var db = await dbFactory.CreateDbContextAsync();
        var payment = await NewPaymentAsync(db, op, req, PaymentMethod.Qris);
        return await CreateQrAsync(db, payment);
    }

    // QRIS shown on the customer PC ("Tambah Waktu"). Counted under the operator of the open shift.
    public async Task<Payment> StartPcQrisAsync(int pcId, int hours)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var session = await db.Sessions.SingleOrDefaultAsync(s => s.PcId == pcId && s.State != SessionState.Ended)
            ?? throw new InvalidOperationException("Login dulu.");
        var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
        return await StartPcQrisAsync(new SaleRequest(SaleKind.AddToSession, pc.PcClassId, hours, pcId, session.Id));
    }

    // Any QRIS shown on a customer PC (top-up, member buy, member register).
    public async Task<Payment> StartPcQrisAsync(SaleRequest req)
    {
        NeedQris();
        await using var db = await dbFactory.CreateDbContextAsync();
        var shift = await db.Shifts.SingleOrDefaultAsync(s => s.ClosedAtUtc == null)
            ?? throw new InvalidOperationException("Kasir belum buka shift. Bayar di kasir.");
        var payment = await NewPaymentAsync(db, shift.OperatorId, shift.Id, req, PaymentMethod.Qris);
#if DEBUG
        if (!midtrans.IsConfigured) return await CreateFakeQrAsync(db, payment);
#endif
        return await CreateQrAsync(db, payment);
    }

    // Cash order from a PC: the operator received the money ("TERIMA").
    public async Task<SaleResult> AcceptOrderAsync(OperatorSession op, int orderId, long cashReceived)
    {
        if (op.Operator is null || op.Shift is null) throw new InvalidOperationException("Buka shift dulu.");
        Payment payment;
        SaleResult result;
        using (await writeLock.EnterAsync())
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            await using var tx = await db.Database.BeginTransactionAsync();
            var now = time.GetUtcNow().UtcDateTime;
            var order = await db.PendingOrders.SingleAsync(o => o.Id == orderId);
            if (!order.IsOpen(now)) throw new InvalidOperationException("Pesanan sudah tidak berlaku.");

            var req = order.Kind switch
            {
                OrderKind.MemberBuy => new SaleRequest(SaleKind.MemberBuy, order.PcClassId, order.Hours, order.PcId, MemberId: order.MemberId),
                OrderKind.MemberRegister => new SaleRequest(SaleKind.MemberRegister, order.PcClassId, order.Hours, order.PcId,
                    Username: order.Username, PasswordHash: order.PasswordHash),
                _ => new SaleRequest(SaleKind.AddToSession, order.PcClassId, order.Hours, order.PcId, order.SessionId)
            };
            payment = await NewPaymentAsync(db, op.Operator.Id, op.Shift.Id, req, PaymentMethod.Cash);
            payment.SetCashReceived(cashReceived);
            db.Payments.Add(payment);
            await db.SaveChangesAsync();

            result = await FulfilAsync(db, payment, op.Operator.DisplayName);
            order.Accept(op.Operator.Id, payment.Id);
            db.AuditLogs.Add(new AuditLog(now, op.Operator.Id, AuditActions.OrderAccepted, $"pesanan {order.Code}"));
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        Paid?.Invoke(payment);
        return result;
    }

    private async Task<Payment> CreateQrAsync(WarnetDbContext db, Payment payment)
    {
        db.Payments.Add(payment);
        await db.SaveChangesAsync();

        var now = time.GetUtcNow().UtcDateTime;
        var orderId = NewOrderId(now, payment.Id);
        payment.SetOrderId(orderId);
        try
        {
            var qr = await midtrans.CreateQrisAsync(orderId, payment.Amount);
            payment.SetQris(orderId, qr.QrString, now.AddMinutes(10));
            KeepTestQr(payment, qr, now.AddMinutes(10));
        }
        catch
        {
            payment.MarkNotPaid(PaymentStatus.Failed);
            await db.SaveChangesAsync();
            throw;
        }
        await db.SaveChangesAsync();
        return payment;
    }

    // Poll every 3 s while the QR is shown. Paid -> sale done (only once). Expired / cancelled -> no income.
    // Alur 10: a QRIS is never expired, cancelled or switched to cash before the gateway answered about it:
    // with the internet down this throws (PaymentCheckText) and the payment stays open (saved, survives a restart).
    public async Task<(PaymentStatus Status, SaleResult? Result)> CheckQrisAsync(int paymentId, string operatorName)
    {
        string orderId;
        DateTime? expires;
        long amount;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var p = await db.Payments.SingleAsync(x => x.Id == paymentId);
            if (p.Status != PaymentStatus.Pending) return (p.Status, null);
            if (!InternetOnline) throw new HttpRequestException(PaymentCheckText);
            if (!midtrans.IsConfigured)   // dev fake QR: only "Simulasi bayar" pays it
                return time.GetUtcNow().UtcDateTime > p.ExpiresAtUtc?.AddMinutes(1)
                    ? (await CloseNotPaidAsync(paymentId, PaymentStatus.Expired), null) : (PaymentStatus.Pending, null);
            (orderId, expires, amount) = (p.OrderId!, p.ExpiresAtUtc, p.Amount);
        }

        var check = await midtrans.CheckAsync(orderId, amount);   // no internet: throws, nothing changes
        _lastChecks[paymentId] = check with { };
        var status = check.Status;
        return status switch
        {
            PaymentStatus.Paid => (PaymentStatus.Paid, await FulfilPaidAsync(paymentId, operatorName)),
            // An answer we cannot trust (401/403/404/5xx/bad signature): never closed by the clock, shown on screen instead.
            PaymentStatus.Pending when !check.Trusted => (PaymentStatus.Pending, null),
            PaymentStatus.Pending when time.GetUtcNow().UtcDateTime > expires?.AddMinutes(1)
                => (await CloseNotPaidAsync(paymentId, PaymentStatus.Expired), null),
            PaymentStatus.Pending => (PaymentStatus.Pending, null),
            _ => (await CloseNotPaidAsync(paymentId, status), null)
        };
    }

    // "Batalkan" or "Ganti ke Tunai": stop the QRIS. No income. Asks the gateway first: a QR that was paid in the
    // meantime is completed instead (returns Paid). Internet down: refused (PaymentCheckText), the QR stays open.
    public async Task<PaymentStatus> CancelQrisAsync(int paymentId)
    {
        string? orderId;
        long amount;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            var p = await db.Payments.SingleAsync(x => x.Id == paymentId);
            if (p.Status != PaymentStatus.Pending) return p.Status;
            (orderId, amount) = (p.OrderId, p.Amount);
        }
        if (!InternetOnline) throw new InvalidOperationException(PaymentCheckText);
        if (orderId is not null && midtrans.IsConfigured)
        {
            try
            {
                var check = await midtrans.CheckAsync(orderId, amount);
                _lastChecks[paymentId] = check;
                if (check.Status == PaymentStatus.Paid)
                {
                    await FulfilPaidAsync(paymentId, "");
                    return PaymentStatus.Paid;
                }
                if (!check.Trusted) throw new InvalidOperationException($"Belum bisa cek ke Midtrans: {check.Error} QRIS tetap terbuka; coba lagi.");
                // Midtrans refuses to cancel (e.g. paid a moment ago): ask again, never cancel a paid QRIS here.
                if (!await midtrans.CancelAsync(orderId))
                {
                    var again = await midtrans.CheckAsync(orderId, amount);
                    _lastChecks[paymentId] = again;
                    if (again.Status == PaymentStatus.Paid)
                    {
                        await FulfilPaidAsync(paymentId, "");
                        return PaymentStatus.Paid;
                    }
                    if (again.Status == PaymentStatus.Pending)
                        throw new InvalidOperationException("Midtrans belum mau membatalkan QRIS ini. QRIS tetap terbuka; coba lagi sebentar.");
                }
            }
            catch (HttpRequestException) { throw new InvalidOperationException(PaymentCheckText); }
        }
        return await CloseNotPaidAsync(paymentId, PaymentStatus.Cancelled);
    }

#if DEBUG
    // DEV ONLY (Debug build): pretend the QRIS was paid, to demo without Midtrans keys.
    public Task<SaleResult> SimulateQrisPaidAsync(int paymentId, string operatorName) => FulfilPaidAsync(paymentId, operatorName);

    // DEV ONLY: QRIS payment without calling Midtrans.
    public async Task<Payment> StartFakeQrisAsync(OperatorSession op, SaleRequest req)
    {
        NeedQris();
        await using var db = await dbFactory.CreateDbContextAsync();
        return await CreateFakeQrAsync(db, await NewPaymentAsync(db, op, req, PaymentMethod.Qris));
    }

    private async Task<Payment> CreateFakeQrAsync(WarnetDbContext db, Payment payment)
    {
        db.Payments.Add(payment);
        await db.SaveChangesAsync();
        payment.SetQris($"DEV-{payment.Id}", "DEV-QRIS-TIDAK-BISA-DIBAYAR", time.GetUtcNow().UtcDateTime.AddMinutes(10));
        await db.SaveChangesAsync();
        return payment;
    }
#endif

    // "Cetak ulang": allowed, but counted and written to the audit log.
    public async Task ReprintAsync(int ticketId, int operatorId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var ticket = await db.GuestTickets.SingleAsync(t => t.Id == ticketId);
        ticket.CountReprint();
        db.AuditLogs.Add(new AuditLog(time.GetUtcNow().UtcDateTime, operatorId, AuditActions.TicketReprinted,
            $"tiket {ticket.Code}, cetak ulang ke-{ticket.ReprintCount}"));
        await db.SaveChangesAsync();
    }

    // List "Penjualan shift ini" with totals.
    public async Task<ShiftSales> GetShiftSalesAsync(int shiftId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var lines = await db.LedgerEntries.Where(l => l.ShiftId == shiftId)
            .OrderByDescending(l => l.Id)
            .Select(l => new SaleLine(l.AtUtc, l.Description, l.Source, l.Amount))
            .ToListAsync();
        return new ShiftSales(lines,
            lines.Where(l => l.Source == LedgerSource.BillingCash).Sum(l => l.Amount),
            lines.Where(l => l.Source == LedgerSource.BillingQris).Sum(l => l.Amount));
    }

    // ---- inside ----

    private static void CheckHours(SaleKind kind, int hours)
    {
        if (kind == SaleKind.MemberRegister)
        {
            if (!MemberRules.AllowedForRegistration(hours))
                throw new InvalidOperationException("Daftar member wajib beli paket 10 Jam atau 100 Jam.");
            return;
        }
        if (hours == PackagePricing.MemberOnlyHours)
        {
            if (kind != SaleKind.MemberBuy) throw new InvalidOperationException("Paket 100 jam khusus member.");
            return;
        }
        if (hours is < PackagePricing.MinHours or > PackagePricing.MaxHours)
            throw new InvalidOperationException($"Pilih {PackagePricing.MinHours}–{PackagePricing.MaxHours} jam.");
    }

    // Checks the sale and makes a Pending payment with the price from the database.
    private Task<Payment> NewPaymentAsync(WarnetDbContext db, OperatorSession op, SaleRequest req, PaymentMethod method)
    {
        var shift = op.Shift ?? throw new InvalidOperationException("Buka shift dulu.");
        var who = op.Operator ?? throw new InvalidOperationException("Operator belum login.");
        return NewPaymentAsync(db, who.Id, shift.Id, req, method);
    }

    private async Task<Payment> NewPaymentAsync(WarnetDbContext db, int operatorId, int shiftId, SaleRequest req, PaymentMethod method)
    {
        CheckHours(req.Kind, req.Hours);
        if (!await db.Shifts.AnyAsync(s => s.Id == shiftId && s.ClosedAtUtc == null))
            throw new InvalidOperationException("Shift sudah ditutup.");

        if (req.Kind == SaleKind.StartSession)
        {
            var pc = await db.Pcs.SingleAsync(p => p.Id == req.PcId);
            if (pc.PcClassId != req.PcClassId) throw new InvalidOperationException("Kelas paket tidak sama dengan kelas PC.");
            if (await db.Sessions.AnyAsync(s => s.PcId == pc.Id && s.State != SessionState.Ended))
                throw new InvalidOperationException($"PC {pc.Number:00} sedang dipakai.");
            // Offline is allowed (Alur 6d "sesi tunggu"): the time starts when the PC connects.
            if (pc.NeedsCheck) throw new InvalidOperationException($"PC {pc.Number:00} sedang dicek. Tandai OK dulu.");
            // Alur 9: held for someone in the queue who is not here yet. ("Sudah datang" unlocks it.)
            if (await QueueService.CalledNameAsync(db, pc.Id) is { } name)
                throw new InvalidOperationException($"PC {pc.Number:00} sedang ditahan untuk antrean ({name}). Tekan SUDAH DATANG kalau orangnya sudah di kasir, atau Lepas PC ini.");
        }
        var pcId = req.PcId;
        if (req.Kind == SaleKind.AddToSession)
        {
            var s = await db.Sessions.SingleAsync(x => x.Id == req.SessionId);
            if (!s.IsRunning) throw new InvalidOperationException("Sesi sudah selesai.");
            var pc = await db.Pcs.SingleAsync(p => p.Id == s.PcId);
            if (pc.PcClassId != req.PcClassId) throw new InvalidOperationException("Kelas paket tidak sama dengan kelas PC.");
            pcId = pc.Id; // remember the PC: its grace waits while this payment is open
        }

        var now = time.GetUtcNow().UtcDateTime;
        var isMember = req.Kind is SaleKind.MemberBuy or SaleKind.MemberRegister;
        if (isMember && !await MemberService.FeatureOnAsync(db))
            throw new InvalidOperationException("Fitur member sedang dimatikan.");

        if (req.Kind == SaleKind.MemberBuy)
        {
            var member = await db.Members.SingleOrDefaultAsync(m => m.Id == req.MemberId)
                ?? throw new InvalidOperationException("Member tidak ditemukan.");
            if (member.Status != MemberStatus.Active) throw new InvalidOperationException("Akun member diblokir.");
        }
        string? hash = null;
        if (req.Kind == SaleKind.MemberRegister)
        {
            if (MemberRules.UsernameError(req.Username) is { } nameError) throw new InvalidOperationException(nameError);
            if (req.PasswordHash is null)
            {
                // New registration: name must be free. (A cash order already reserved its own name.)
                if (MemberRules.PasswordError(req.Password) is { } pwError) throw new InvalidOperationException(pwError);
                if (await UsernameTakenAsync(db, req.Username!, now))
                    throw new InvalidOperationException("Username sudah dipakai. Pilih yang lain.");
            }
            hash = req.PasswordHash ?? HashMemberPassword(req.Password!);
        }

        var prices = await db.Packages.Where(p => p.PcClassId == req.PcClassId && p.Active && (isMember || !p.MemberOnly))
            .ToDictionaryAsync(p => p.Hours, p => p.Price);
        if ((req.Hours == PackagePricing.MemberOnlyHours || req.Kind == SaleKind.MemberRegister) && !prices.ContainsKey(req.Hours))
            throw new InvalidOperationException($"Paket {req.Hours} Jam tidak dijual.");
        var payment = new Payment(req.Kind, req.PcClassId, req.Hours, PackagePricing.PriceForPurchase(prices, req.Hours), method,
            operatorId, shiftId, now, pcId, req.SessionId);
        if (req.MemberId is { } memberId) payment.SetMember(memberId);
        if (hash is not null) payment.SetNewMember(req.Username!, hash);
        return payment;
    }

    private async Task<SaleResult> FulfilPaidAsync(int paymentId, string operatorName)
    {
        ForgetTestQr(paymentId);
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var payment = await db.Payments.SingleAsync(p => p.Id == paymentId);
        var wasPending = payment.Status == PaymentStatus.Pending;
        var result = await FulfilAsync(db, payment, operatorName);
        await tx.CommitAsync();
        if (wasPending) Paid?.Invoke(result.Payment); // only the first time
        return result;
    }

    // Paid -> give the hours. Idempotent: a payment is completed only once.
    private async Task<SaleResult> FulfilAsync(WarnetDbContext db, Payment payment, string operatorName)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (!payment.MarkPaid(now)) return new SaleResult(payment, null); // already done before

        if (payment.Kind == SaleKind.Food)   // Alur 8: food order (stock, number, F&B income)
        {
            await FoodService.FulfilAsync(db, payment, now);
            await db.SaveChangesAsync();
            return new SaleResult(payment, null);
        }

        var cls = await db.PcClasses.SingleAsync(c => c.Id == payment.PcClassId);
        // Alur 11: validity from Pengaturan → Harga, split over the packages that are sold now.
        var sold = await db.Packages.Where(p => p.PcClassId == payment.PcClassId && p.Active).Select(p => p.Hours).ToListAsync();
        var batch = HourBatch.Bought(payment.PcClassId, payment.Hours, now, payment.Id,
            PackageValidity.ForPurchaseUtc(payment.Hours, now, sold, settings is null ? PriceRules.DefaultValidity : await settings.ValidityAsync(db)));
        TicketDocument? ticketDoc = null;
        string refType;
        int refId;
        string description;

        switch (payment.Kind)
        {
            case SaleKind.GuestTicket:
            {
                var code = TicketCodes.NewCode(c => db.GuestTickets.Any(t => t.Code == c && t.ValidUntilUtc > now));
                var pin = TicketCodes.NewPin();
                var ticket = new GuestTicket(code, PinHasher.HashPassword(null!, pin), cls.Id, now, payment.OperatorId);
                ticket.IncludeBatch(batch);
                db.GuestTickets.Add(ticket);
                await db.SaveChangesAsync();

                batch.AssignToTicket(ticket.Id);
                payment.SetTicketId(ticket.Id);
                (refType, refId) = ("GuestTicket", ticket.Id);
                description = $"Tiket {cls.Name} {PackageText(payment.Hours, sold)}";
                ticketDoc = new TicketDocument(code, pin, cls.Name, PackageText(payment.Hours, sold), payment.Amount,
                    ticket.ValidUntilUtc, operatorName, now);
                break;
            }
            case SaleKind.StartSession:
            {
                var pc = await db.Pcs.SingleAsync(p => p.Id == payment.PcId);
                if (await db.Sessions.AnyAsync(s => s.PcId == pc.Id && s.State != SessionState.Ended))
                    throw new InvalidOperationException($"PC {pc.Number:00} sedang dipakai.");
                var session = PcSession.StartByOperator(pc.Id, now);
                if (heartbeats is not null && !heartbeats.IsOnline(pc.Id)) session.Pause(PauseKind.WaitingPower); // "sesi tunggu"
                db.Sessions.Add(session);
                await db.SaveChangesAsync();

                batch.AssignToSession(session.Id);
                payment.SetSessionId(session.Id);
                (refType, refId) = ("Session", session.Id);
                description = $"Sesi tamu PC {pc.Number:00} {PackageText(payment.Hours, sold)}";
                db.AuditLogs.Add(new AuditLog(now, payment.OperatorId, AuditActions.SessionStarted, $"PC {pc.Number:00}"));
                break;
            }
            case SaleKind.MemberBuy:
            {
                var member = await db.Members.SingleAsync(m => m.Id == payment.MemberId);
                batch.AssignToMember(member.Id);
                db.HourBatches.Add(batch);
                // Playing right now on this PC? The new hours count at once (also ends grace).
                var running = await db.Sessions.SingleOrDefaultAsync(s => s.MemberId == member.Id && s.State != SessionState.Ended);
                if (running is not null)
                    running.HoursAdded([.. await BatchesOfAsync(db, running, cls.Id), batch], now);
                (refType, refId) = ("Member", member.Id);
                description = $"Member {member.Username}: beli {PackagePricing.DescribePurchase(payment.Hours, sold)} {cls.Name}";
                break;
            }
            case SaleKind.MemberRegister:
            {
                // The account is made only now, after payment.
                if (await db.Members.AnyAsync(m => m.Username == payment.Username))
                    throw new InvalidOperationException("Username sudah dipakai.");
                var member = new Member(payment.Username!, payment.PasswordHash!, now);
                db.Members.Add(member);
                await db.SaveChangesAsync();

                batch.AssignToMember(member.Id);
                db.HourBatches.Add(batch);
                payment.SetMember(member.Id);
                payment.ClearNewMemberSecret();
                db.AuditLogs.Add(new AuditLog(now, payment.OperatorId, AuditActions.MemberCreated, $"member {member.Username}"));

                // Registered on a PC: start playing there right away (if the PC is still free).
                if (payment.PcId is { } regPc && !await db.Sessions.AnyAsync(s => s.PcId == regPc && s.State != SessionState.Ended))
                {
                    var session = PcSession.StartWithMember(regPc, member.Id, now);
                    db.Sessions.Add(session);
                    await db.SaveChangesAsync();
                    payment.SetSessionId(session.Id);
                }
                (refType, refId) = ("Member", member.Id);
                description = $"Member baru {member.Username}: daftar {payment.Hours} Jam {cls.Name}";
                break;
            }
            default: // AddToSession
            {
                var session = await db.Sessions.SingleAsync(s => s.Id == payment.SessionId);
                var pc = await db.Pcs.SingleAsync(p => p.Id == session.PcId);
                if (session.TicketId is { } ticketId)
                {
                    batch.AssignToTicket(ticketId);
                    (await db.GuestTickets.SingleAsync(t => t.Id == ticketId)).IncludeBatch(batch);
                }
                else batch.AssignToSession(session.Id);

                db.HourBatches.Add(batch);
                var batches = await BatchesOfAsync(db, session, pc.PcClassId);
                session.HoursAdded([.. batches, batch], now);
                (refType, refId) = ("Session", session.Id);
                description = $"Tambah paket PC {pc.Number:00} {PackageText(payment.Hours, sold)}";
                break;
            }
        }

        if (db.Entry(batch).State == EntityState.Detached) db.HourBatches.Add(batch);
        db.LedgerEntries.Add(new LedgerEntry(now, payment, refType, refId, description));
        db.AuditLogs.Add(new AuditLog(now, payment.OperatorId, AuditActions.Sale,
            $"{description}, {payment.Method}, {payment.Amount}"));
        await db.SaveChangesAsync();
        return new SaleResult(payment, ticketDoc);
    }

    private async Task<PaymentStatus> CloseNotPaidAsync(int paymentId, PaymentStatus status)
    {
        ForgetTestQr(paymentId);
        await using var db = await dbFactory.CreateDbContextAsync();
        var p = await db.Payments.SingleAsync(x => x.Id == paymentId);
        if (p.Status != PaymentStatus.Pending) return p.Status;
        p.MarkNotPaid(status);
        db.AuditLogs.Add(new AuditLog(time.GetUtcNow().UtcDateTime, p.OperatorId, AuditActions.PaymentNotPaid,
            $"{p.OrderId} {status}"));
        await db.SaveChangesAsync();
        return status;
    }

    // The batches a session can use: its own (operator-started) or its ticket's, of the PC's class.
    internal static Task<List<HourBatch>> BatchesOfAsync(WarnetDbContext db, PcSession s, int pcClassId) =>
        s.TicketId is { } ticketId
            ? db.HourBatches.Where(b => b.TicketId == ticketId && b.PcClassId == pcClassId).ToListAsync()
        : s.MemberId is { } memberId
            ? db.HourBatches.Where(b => b.MemberId == memberId && b.PcClassId == pcClassId).ToListAsync()
            : db.HourBatches.Where(b => b.SessionId == s.Id).ToListAsync();

    // "6 Jam (5 Jam + 1 Jam)", or just "5 Jam" / "100 Jam". sizes = the packages sold (Alur 11), default all.
    public static string PackageText(int hours, IEnumerable<int>? sizes = null)
    {
        var parts = PackagePricing.DescribePurchase(hours, sizes);
        return parts == $"{hours} Jam" ? parts : $"{hours} Jam ({parts})";
    }
}
