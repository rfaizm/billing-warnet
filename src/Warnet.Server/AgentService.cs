using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Warnet.Contracts;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// Everything a customer PC can ask the server (the hub only forwards to here).
public sealed class AgentService(
    IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, SaleService sales,
    OpenPayments openPayments, WriteLock writeLock, MemberService? memberService = null, FoodService? food = null, PcLive? live = null,
    SettingsService? settings = null)
{
    private readonly MemberService _members = memberService ?? new MemberService(dbFactory, time);
    private readonly Dictionary<int, int> _memberAtPc = []; // PC -> member on the saldo screen (not playing yet)
    public const int MaxWrongTries = 5;
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);

#if DEBUG
    // DEV ONLY: accepted only in Debug builds (FakeAgent, Agent.UI --pc N). Real PCs pair with a 6-digit code (Alur 11).
    public const string DevToken = "dev-agent-token";
#endif
    // Debug: true (dev token works). Release: false, only paired PCs. Tests set it false to act like Release.
    public bool AllowDevToken { get; set; } = SaleService.IsDebug;

    private static readonly PasswordHasher<GuestTicket> PinHasher = new();
    private readonly Dictionary<int, (int Fails, DateTimeOffset? Until)> _tries = []; // per PC

    // First message of a PC. Returns the PC id, or null when not allowed.
    // Alur 11: the first setup (or a restore) is done. Before that, unknown keys are not "unpaired" (AgentHub).
    public async Task<bool> IsSetUpAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Operators.AnyAsync();
    }

    // Alur 11: a paired PC is found by its key (only the hash is stored). The dev token works in Debug only.
    public async Task<int?> HelloAsync(AgentHello hello)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        Pc? pc;
        if (hello.Token is { Length: > 0 } token)
        {
            var hash = PairingRules.Hash(token);
            pc = await db.Pcs.SingleOrDefaultAsync(p => p.TokenHash == hash && p.Registered);
        }
        else
        {
#if DEBUG
            if (!AllowDevToken || hello.DevToken != DevToken) return null;
            pc = await db.Pcs.SingleOrDefaultAsync(p => p.Number == hello.PcNumber && p.Registered);
#else
            return null;
#endif
        }
        if (pc is null) return null;
        // Alur 6d: remember the wired MAC for "Nyalakan PC".
        if (WakeOnLanPacket.Normalize(hello.Mac) is { } mac && pc.MacAddress != mac)
        {
            pc.SetMac(mac);
            await db.SaveChangesAsync();
        }
        return pc.Id;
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
        if (pc.NeedsCheck) return Fail(CheckingText);
        if (await QueueService.CalledNameAsync(db, pcId) is not null) return Fail(QueueService.HeldText);   // Alur 9

        if (await db.Sessions.AnyAsync(s => s.PcId == pcId && s.State != SessionState.Ended))
            return Fail("PC ini sedang dipakai.");

        var ticket = await db.GuestTickets.Where(x => x.Code == (code ?? "").Trim())
            .OrderByDescending(x => x.CreatedAtUtc).FirstOrDefaultAsync();
        if (ticket is null || PinHasher.VerifyHashedPassword(ticket, ticket.PinHash, (pin ?? "").Trim()) == PasswordVerificationResult.Failed)
        {
            db.AuditLogs.Add(new AuditLog(nowUtc, null, AuditActions.TicketLoginFailed, $"PC {pc.Number:00}, kode {code}"));
            await db.SaveChangesAsync();
            return Fail(CountWrongTry(pcId, now, "Kode atau PIN salah ({0}/{1})."));
        }
        lock (_tries) _tries.Remove(pcId);

        if (ticket.VoidedAtUtc is not null) return Fail("Tiket ini sudah dibatalkan kasir.");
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
        lock (_memberAtPc) _memberAtPc.Remove(pcId);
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

    // ================= Alur 4: members on the PC =================

    // Member login. Same 5-tries / 60 s lock as tickets. Never kicks the first PC.
    public async Task<LoginResult> LoginMemberAsync(int pcId, string username, string password)
    {
        var now = time.GetUtcNow();
        lock (_tries)
            if (_tries.TryGetValue(pcId, out var t) && t.Until > now)
                return Fail($"Terlalu banyak percobaan salah. Coba lagi dalam {(int)Math.Ceiling((t.Until.Value - now).TotalSeconds)} detik.");

        await using var db = await dbFactory.CreateDbContextAsync();
        if (!await MemberService.FeatureOnAsync(db)) return Fail("Fitur member sedang dimatikan.");
        var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
        if (pc.NeedsCheck) return Fail(CheckingText);
        if (await QueueService.CalledNameAsync(db, pcId) is not null) return Fail(QueueService.HeldText);   // Alur 9
        if (await db.Sessions.AnyAsync(s => s.PcId == pcId && s.State != SessionState.Ended)) return Fail("PC ini sedang dipakai.");

        var member = await _members.CheckLoginAsync(username, password);
        if (member is null)
        {
            db.AuditLogs.Add(new AuditLog(now.UtcDateTime, null, AuditActions.MemberLoginFailed,
                $"PC {pc.Number:00}, username {MemberRules.Normalize(username)}"));
            await db.SaveChangesAsync();
            return Fail(CountWrongTry(pcId, now, "Username atau password salah. ({0}/{1})"));
        }
        lock (_tries) _tries.Remove(pcId);

        var other = await PlayingOnAsync(db, member.Id);
        if (other is { } otherPc && otherPc != pc.Number)
            return Fail($"Akun sedang dipakai di PC {otherPc:00}. Keluar dulu di sana.");

        lock (_memberAtPc) _memberAtPc[pcId] = member.Id;
        if (!member.MustChangePassword && member.FirstLoginAtUtc is null)   // Alur 12: a new password first, then counted
        {
            db.Members.Attach(member);
            member.MarkLoggedIn(now.UtcDateTime);
        }
        db.AuditLogs.Add(new AuditLog(now.UtcDateTime, null, AuditActions.MemberLoginOk, $"PC {pc.Number:00}, member {member.Username}"));
        await db.SaveChangesAsync();
        return new LoginResult(true, null);
    }

    // First login after a reset: new password (twice) before the saldo screen.
    public async Task<LoginResult> ChangeMemberPasswordAsync(int pcId, ChangePasswordRequest req)
    {
        if (MemberAt(pcId) is not { } memberId) return Fail("Login dulu.");
        try { await _members.ChangePasswordAsync(memberId, req.Password, req.Repeat); }
        catch (InvalidOperationException ex) { return Fail(ex.Message); }
        return new LoginResult(true, null);
    }

    // "MULAI MAIN": start the session of the member on this PC.
    // One running session per member: checked here AND by a unique database index (two PCs at the same moment).
    public async Task<LoginResult> StartMemberSessionAsync(int pcId)
    {
        if (MemberAt(pcId) is not { } memberId) return Fail("Login dulu.");
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        if (!await MemberService.FeatureOnAsync(db)) return Fail("Fitur member sedang dimatikan.");
        var member = await db.Members.SingleAsync(m => m.Id == memberId);
        if (member.MustChangePassword) return Fail("Ganti password dulu.");
        var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
        if (pc.NeedsCheck) return Fail(CheckingText);
        if (await QueueService.CalledNameAsync(db, pcId) is not null) return Fail(QueueService.HeldText);   // Alur 9
        var cls = await db.PcClasses.SingleAsync(c => c.Id == pc.PcClassId);
        var batches = await db.HourBatches.Where(b => b.MemberId == memberId && b.PcClassId == pc.PcClassId).ToListAsync();
        if (PcSession.MinutesLeft(batches, now) == 0) return Fail($"Saldo {cls.Name} kamu 0. Beli paket dulu.");
        if (await db.Sessions.AnyAsync(s => s.PcId == pcId && s.State != SessionState.Ended)) return Fail("PC ini sedang dipakai.");
        if (await PlayingOnAsync(db, memberId) is { } otherPc) return Fail($"Akun sedang dipakai di PC {otherPc:00}. Keluar dulu di sana.");

        db.Sessions.Add(PcSession.StartWithMember(pcId, memberId, now));
        db.AuditLogs.Add(new AuditLog(now, null, AuditActions.SessionStarted, $"PC {pc.Number:00}, member {member.Username}"));
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { return Fail("Akun sedang dipakai di PC lain. Keluar dulu di sana."); }
        lock (_memberAtPc) _memberAtPc.Remove(pcId);
        return new LoginResult(true, null);
    }

    // "Keluar" on the saldo screen (not playing): back to the lock screen.
    public async Task LeaveMemberHomeAsync(int pcId)
    {
        await CancelPurchaseAsync(pcId);
        lock (_memberAtPc) _memberAtPc.Remove(pcId);
    }

    // Prices for the registration cards: 5 h (shown greyed), 10 h, 100 h, with the validity saved in Pengaturan → Harga.
    public async Task<List<HourPrice>> GetRegisterPricesAsync(int pcId)
    {
        var prices = await sales.PricesAsync(await ClassOfAsync(pcId), forMember: true);
        var validity = settings is null ? PriceRules.DefaultValidity : await settings.ValidityAsync();
        return new[] { 5, 10, PackagePricing.MemberOnlyHours }.Where(prices.ContainsKey)
            .Select(h => new HourPrice(h, prices[h], true, PriceRules.ValidityText(h, validity.GetValueOrDefault(h, PriceRules.DefaultValidity[h])))).ToList();
    }

    // "Daftar member" on the PC. The account is made ONLY after payment (QRIS paid, or cashier TERIMA).
    public async Task<PurchaseResult> RequestRegisterAsync(int pcId, RegisterRequest req)
    {
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var now = time.GetUtcNow().UtcDateTime;
            if (!await MemberService.FeatureOnAsync(db)) throw new InvalidOperationException("Fitur member sedang dimatikan.");
            if (MemberRules.UsernameError(req.Username) is { } nameError) throw new InvalidOperationException(nameError);
            if (MemberRules.PasswordError(req.Password, req.Repeat) is { } pwError) throw new InvalidOperationException(pwError);
            if (!MemberRules.AllowedForRegistration(req.Hours))
                throw new InvalidOperationException("Daftar member wajib beli 10 Jam atau 100 Jam.");
            if (await db.Sessions.AnyAsync(s => s.PcId == pcId && s.State != SessionState.Ended) || MemberAt(pcId) is not null)
                throw new InvalidOperationException("PC ini sedang dipakai.");
            if (await db.Pcs.AnyAsync(p => p.Id == pcId && p.NeedsCheck)) throw new InvalidOperationException(CheckingText);
            if (await QueueService.CalledNameAsync(db, pcId) is not null) throw new InvalidOperationException(QueueService.HeldText);   // Alur 9

            var state = await GetStateAsync(pcId);
            if (state.PendingOrder is not null || state.OpenQris is not null)
                return new PurchaseResult(true, null, state.PendingOrder, state.OpenQris); // one at a time
            if (await SaleService.UsernameTakenAsync(db, req.Username, now))
                throw new InvalidOperationException("Username sudah dipakai. Pilih yang lain.");

            var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
            var sale = new SaleRequest(SaleKind.MemberRegister, pc.PcClassId, req.Hours, pcId, Username: req.Username, Password: req.Password);
            if (req.Method == PayMethod.Qris)
            {
                var p = await sales.StartPcQrisAsync(sale);
                return new PurchaseResult(true, null, null, new QrisDto(p.Id, p.QrString!, p.Amount, p.ExpiresAtUtc!.Value));
            }

            // Cash: the username is reserved while this order is open (15 minutes).
            var prices = await sales.PricesAsync(pc.PcClassId, forMember: true);
            var code = TicketCodes.NewOrderCode(c => db.PendingOrders.Any(o => o.Code == c && o.Status == OrderStatus.Pending));
            var order = new PendingOrder(code, pcId, null, pc.PcClassId, req.Hours, prices[req.Hours], now,
                OrderKind.MemberRegister, username: req.Username, passwordHash: SaleService.HashMemberPassword(req.Password));
            db.PendingOrders.Add(order);
            db.AuditLogs.Add(new AuditLog(now, null, AuditActions.OrderCreated,
                $"PC {pc.Number:00}, pesanan {code}, daftar member {order.Username} {req.Hours} jam"));
            await db.SaveChangesAsync();
            return new PurchaseResult(true, null, ToDto(order), null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            return new PurchaseResult(false, ex.Message, null, null);
        }
    }

    public const string CheckingText = "PC ini sedang dicek operator. Silakan pakai PC lain.";

    // Someone is on the saldo screen of this PC (logged in, not playing yet).
    public bool HasMemberOnScreen(int pcId) => MemberAt(pcId) is not null;

    private int? MemberAt(int pcId)
    {
        lock (_memberAtPc) return _memberAtPc.TryGetValue(pcId, out var id) ? id : null;
    }

    // PC number where this member is playing now, or null.
    private static async Task<int?> PlayingOnAsync(WarnetDbContext db, int memberId) =>
        await db.Sessions.Where(s => s.MemberId == memberId && s.State != SessionState.Ended)
            .Join(db.Pcs, s => s.PcId, p => p.Id, (s, p) => (int?)p.Number).FirstOrDefaultAsync();

    // The member on this PC (saldo screen or playing), for prices and purchases.
    private async Task<int?> MemberContextAsync(int pcId)
    {
        if (MemberAt(pcId) is { } id) return id;
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Sessions.Where(s => s.PcId == pcId && s.State != SessionState.Ended).Select(s => s.MemberId).FirstOrDefaultAsync();
    }

    // ================= buying time (guests and members) =================

    // Prices for the quick buttons of the hour picker (class of this PC). Members also see 100 h.
    public async Task<List<HourPrice>> GetPricesAsync(int pcId)
    {
        var forMember = await MemberContextAsync(pcId) is not null;
        var prices = await sales.PricesAsync(await ClassOfAsync(pcId), forMember);
        var list = HourInput.QuickHours.Select(h => new HourPrice(h, PackagePricing.PriceFor(prices, h), h > 1 && prices.ContainsKey(h))).ToList();
        if (forMember && prices.TryGetValue(PackagePricing.MemberOnlyHours, out var big))
            list.Add(new HourPrice(PackagePricing.MemberOnlyHours, big, true));
        return list;
    }

    public async Task<QuoteDto> QuoteAsync(int pcId, int hours)
    {
        var q = await sales.QuoteAsync(await ClassOfAsync(pcId), hours, forMember: await MemberContextAsync(pcId) is not null);
        return new QuoteDto(q.Hours, q.Price, q.Breakdown, q.ExpiresAtUtc, q.EndsToday, q.CheaperHint?.Hours, q.CheaperHint?.Price);
    }

    // "Tambah Waktu" / "Beli paket" on the PC: QRIS on the screen, or a cash order with a 4-digit code.
    public async Task<PurchaseResult> RequestPurchaseAsync(int pcId, PurchaseRequest req)
    {
        try
        {
            var now = time.GetUtcNow().UtcDateTime;
            var memberId = await MemberContextAsync(pcId);
            var classId = await ClassOfAsync(pcId);
            var quote = await sales.QuoteAsync(classId, req.Hours, memberId is not null); // checks hours (100 h members only)

            var state = await GetStateAsync(pcId);
            if (state.Screen == PcScreen.Locked) return new PurchaseResult(false, "Login dulu.", null, null);
            if (state.PendingOrder is not null || state.OpenQris is not null)
                return new PurchaseResult(true, null, state.PendingOrder, state.OpenQris); // finish / cancel that one first

            if (req.Method == PayMethod.Qris)
            {
                var p = memberId is { } mid
                    ? await sales.StartPcQrisAsync(new SaleRequest(SaleKind.MemberBuy, classId, req.Hours, pcId, MemberId: mid))
                    : await sales.StartPcQrisAsync(pcId, req.Hours);
                return new PurchaseResult(true, null, null, new QrisDto(p.Id, p.QrString!, p.Amount, p.ExpiresAtUtc!.Value));
            }

            await using var db = await dbFactory.CreateDbContextAsync();
            var session = await db.Sessions.SingleOrDefaultAsync(s => s.PcId == pcId && s.State != SessionState.Ended);
            if (session is null && memberId is null) return new PurchaseResult(false, "Login dulu.", null, null);
            var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
            var code = TicketCodes.NewOrderCode(c => db.PendingOrders.Any(o => o.Code == c && o.Status == OrderStatus.Pending));
            var order = memberId is { } member
                ? new PendingOrder(code, pcId, session?.Id, classId, req.Hours, quote.Price, now, OrderKind.MemberBuy, memberId: member)
                : new PendingOrder(code, pcId, session!.Id, classId, req.Hours, quote.Price, now);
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

    // Close the QR / cancel the cash order. No income. (A reserved username is free again.)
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
        // Internet down: the QR stays open until the gateway can be asked (it may already be paid). Alur 10.
        if (qrisId is { } id)
            try { await sales.CancelQrisAsync(id); }
            catch (InvalidOperationException) { }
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

    // ================= Alur 8: pesan makanan (QRIS only) =================

    public async Task<FoodMenuDto> FoodMenuAsync(int pcId)
    {
        if (food is null) return new FoodMenuDto(false, "Pesan makanan belum tersedia.", []);
        var reason = await food.PcBlockedAsync(pcId);
        var items = (await food.MenuAsync()).Select(m => new FoodMenuItemDto(m.ProductId, m.Name, m.Category.ToString(), m.Price,
            Math.Max(0, m.Available), m.Low, m.PhotoFile is null ? null : $"/photos/{m.PhotoFile}")).ToList();   // never the cost price
        return new FoodMenuDto(reason is null, reason, items);
    }

    public async Task<FoodOrderResult> OrderFoodAsync(int pcId, FoodOrderRequest req)
    {
        if (food is null) return new FoodOrderResult(false, "Pesan makanan belum tersedia.", null);
        try
        {
            var lines = (req.Items ?? []).Select(i => new CartLine(i.ProductId, i.Qty)).ToList();
            var p = await food.StartPcQrisAsync(pcId, lines, req.Note);   // price, stock and PC decided here
            return new FoodOrderResult(true, null, new QrisDto(p.Id, p.QrString!, p.Amount, p.ExpiresAtUtc!.Value));
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException)
        {
            return new FoodOrderResult(false, ex.Message, null);
        }
    }

    public async Task CancelFoodAsync(int pcId)
    {
        if (food is null) return;
        try { await food.CancelPcQrisAsync(pcId); }
        catch (InvalidOperationException) { }   // internet down: the food QR stays open until it can be checked (Alur 10)
    }

#if DEBUG
    public async Task SimulateFoodPaidAsync(int pcId)
    {
        if (food is not null && await food.OpenPcQrisAsync(pcId) is { } p) await sales.SimulateQrisPaidAsync(p.Id, "");
    }
#endif

    // Everything the PC needs to show. Sent every second.
    public async Task<PcStateDto> GetStateAsync(int pcId) => (await GetStatesAsync([pcId]))[pcId];

    // The screens of several PCs at once (pushed every second): the shared data is read ONCE for all of them,
    // instead of ~12 queries per PC. Same result as one PC at a time (GetStateAsync uses this too).
    public async Task<Dictionary<int, PcStateDto>> GetStatesAsync(IReadOnlyCollection<int> pcIds)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var pcs = await db.Pcs.AsNoTracking().Where(p => pcIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var classes = await db.PcClasses.AsNoTracking().ToDictionaryAsync(c => c.Id);
        var featureOn = await MemberService.FeatureOnAsync(db);
        // Alur 11: the banner (Pengaturan → Banner). Off: nothing. No text: the automatic 100-hour promo (members on).
        var banner = settings is null ? new BannerSettings("", true, null) : await settings.BannerAsync(db);
        var promos = new Dictionary<int, string?>();
        foreach (var c in classes.Values)
            promos[c.Id] = !banner.On ? null : banner.Text.Length > 0 ? banner.Text : featureOn ? await PromoAsync(db, c) : null;
        var bannerImage = banner is { On: true, ImageFile: { } img } ? $"/banner/{img}" : null;
        var sessions = (await db.Sessions.Where(s => pcIds.Contains(s.PcId) && s.State != SessionState.Ended).ToListAsync())
            .GroupBy(s => s.PcId).ToDictionary(g => g.Key, g => g.Single());
        var orders = (await db.PendingOrders.AsNoTracking()
                .Where(o => pcIds.Contains(o.PcId) && o.Status == OrderStatus.Pending && o.ExpiresAtUtc > now).ToListAsync())
            .GroupBy(o => o.PcId).ToDictionary(g => g.Key, g => g.First());
        var openQris = await db.Payments.AsNoTracking()
            .Where(p => p.PcId != null && pcIds.Contains(p.PcId.Value) && p.Status == PaymentStatus.Pending && p.Method == PaymentMethod.Qris
                && p.ExpiresAtUtc > now)
            .ToListAsync();
        var qrisOf = openQris.Where(p => PcQrisKinds.Contains(p.Kind)).GroupBy(p => p.PcId!.Value).ToDictionary(g => g.Key, g => g.MaxBy(p => p.Id)!);
        var foodQrisOf = openQris.Where(p => p.Kind == SaleKind.Food).GroupBy(p => p.PcId!.Value).ToDictionary(g => g.Key, g => g.MaxBy(p => p.Id)!);
        var since = now.AddHours(-FoodService.PcStatusHours);
        var latestFood = food is null || sessions.Count == 0 ? [] : (await db.FoodOrders.Include(o => o.Items)
                .Where(o => o.PcId != null && pcIds.Contains(o.PcId.Value) && o.Source == FoodSource.Pc && o.PaidAtUtc > since).ToListAsync())
            .GroupBy(o => o.PcId!.Value).ToDictionary(g => g.Key, g => g.MaxBy(o => o.Id)!);
        var held = await QueueService.CalledPcIdsAsync(db, pcIds);   // Alur 9: "PC INI SEDANG DITAHAN"

        var result = new Dictionary<int, PcStateDto>();
        foreach (var pcId in pcIds)
        {
            var pc = pcs[pcId];
            var cls = classes[pc.PcClassId];
            result[pcId] = (await StateAsync(db, now, pc, cls, featureOn, promos[cls.Id], sessions.GetValueOrDefault(pcId),
                orders.GetValueOrDefault(pcId), qrisOf.GetValueOrDefault(pcId), foodQrisOf.GetValueOrDefault(pcId), latestFood.GetValueOrDefault(pcId),
                held.Contains(pcId))) with { BannerImage = bannerImage };
        }
        return result;
    }

    private async Task<PcStateDto> StateAsync(WarnetDbContext db, DateTime now, Pc pc, PcClass cls, bool featureOn, string? promo,
        PcSession? session, PendingOrder? order, Payment? qris, Payment? fq, FoodOrder? fo, bool held = false)
    {
        var pcId = pc.Id;
        var orderDto = order is null ? null : ToDto(order);
        var notice = live?.Notice(pcId) ?? (session is null ? pc.LockNotice : null);   // Alur 10
        var qrisOff = !sales.QrisAvailable;
        var qrisDto = qris is null ? null : new QrisDto(qris.Id, qris.QrString!, qris.Amount, qris.ExpiresAtUtc!.Value);

        if (session is null)
        {
            if (MemberAt(pcId) is { } homeId)
                return new PcStateDto(pc.Number, cls.Name, PcScreen.MemberHome, 0, 0, false, null, null, orderDto, qrisDto,
                    await MemberHomeAsync(db, homeId, cls, now), featureOn, promo, Notice: notice, QrisOff: qrisOff);
            // Lock screen (maybe a registration is waiting for payment). "Perlu dicek": login refused.
            return new PcStateDto(pc.Number, cls.Name, pc.NeedsCheck ? PcScreen.Checking : held ? PcScreen.Held : PcScreen.Locked, 0, 0, false, null, null, orderDto, qrisDto,
                null, featureOn, promo, Notice: notice, QrisOff: qrisOff);
        }

        var batches = await SaleService.BatchesOfAsync(db, session, pc.PcClassId);
        var ticket = session.TicketId is { } tid ? await db.GuestTickets.SingleAsync(t => t.Id == tid) : null;
        QrisDto? foodQris = null;
        FoodStatusDto? foodStatus = null;
        if (food is not null)
        {
            if (fq is not null) foodQris = new QrisDto(fq.Id, fq.QrString!, fq.Amount, fq.ExpiresAtUtc!.Value);
            if (fo is not null && await FoodService.ViewAsync(db, fo) is { } v)
                foodStatus = new FoodStatusDto(v.No!, v.StatusText, v.ItemsText, v.Status is not (FoodStatus.New or FoodStatus.Cooking));
        }
        var grace = session.State == SessionState.Grace;

        return new PcStateDto(
            pc.Number, cls.Name,
            session.Paused != PauseKind.None ? PcScreen.Paused : grace ? PcScreen.Grace : PcScreen.Playing,
            session.SecondsLeft(batches, now),
            session.GraceSecondsLeft(now),
            grace && (order is not null || qris is not null || openPayments.IsOpen(pcId)),
            ticket?.Code, ticket?.ValidUntilUtc,
            orderDto, qrisDto,
            session.MemberId is { } mid ? await MemberHomeAsync(db, mid, cls, now) : null,
            featureOn, promo, foodQris, foodStatus, notice, qrisOff);
    }

    // Saldo screen data: balance of this PC's class, packages (soonest expiry first = used first), other classes.
    private static async Task<MemberHomeDto> MemberHomeAsync(WarnetDbContext db, int memberId, PcClass cls, DateTime nowUtc)
    {
        var member = await db.Members.SingleAsync(m => m.Id == memberId);
        var usable = await db.HourBatches
            .Where(b => b.MemberId == memberId && b.MinutesBalance > 0 && b.ExpiresAtUtc > nowUtc)
            .OrderBy(b => b.ExpiresAtUtc).ThenBy(b => b.PurchasedAtUtc).ToListAsync();
        var mine = usable.Where(b => b.PcClassId == cls.Id).ToList();
        var names = await db.PcClasses.ToDictionaryAsync(c => c.Id, c => c.Name);
        var others = usable.Where(b => b.PcClassId != cls.Id).GroupBy(b => b.PcClassId)
            .Select(g => new ClassBalanceDto(names[g.Key], g.Sum(b => (long)b.MinutesBalance))).ToList();
        return new MemberHomeDto(member.Username, member.MustChangePassword, cls.Name, mine.Sum(b => (long)b.MinutesBalance),
            mine.Select((b, i) => new MemberBatchDto(b.PackageName, b.MinutesBalance, b.ExpiresAtUtc, i == 0)).ToList(), others,
            member.MustChangePassword && member.FirstLoginAtUtc is null);
    }

    // "PROMO · Paket 100 Jam Regular Rp600.000 · khusus member"
    private static async Task<string?> PromoAsync(WarnetDbContext db, PcClass cls)
    {
        var price = await db.Packages.Where(p => p.PcClassId == cls.Id && p.Hours == PackagePricing.MemberOnlyHours && p.Active)
            .Select(p => (long?)p.Price).FirstOrDefaultAsync();
        return price is { } rp ? $"PROMO · Paket 100 Jam {cls.Name} {Fmt.Rp(rp)} · khusus member" : null;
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

    // QRIS kinds shown on a PC screen.
    public static readonly SaleKind[] PcQrisKinds = [SaleKind.AddToSession, SaleKind.MemberBuy, SaleKind.MemberRegister];

    private static Task<int?> OpenQrisIdAsync(WarnetDbContext db, int pcId, DateTime nowUtc) =>
        db.Payments.Where(p => p.PcId == pcId && PcQrisKinds.Contains(p.Kind) && p.Method == PaymentMethod.Qris
                && p.Status == PaymentStatus.Pending && p.ExpiresAtUtc > nowUtc)
            .OrderByDescending(p => p.Id).Select(p => (int?)p.Id).FirstOrDefaultAsync();

    private async Task<int> ClassOfAsync(int pcId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Pcs.Where(p => p.Id == pcId).Select(p => p.PcClassId).SingleAsync();
    }

    // message = "... ({0}/{1})" -> "(2/5)". The 5th wrong try locks this PC's login for 60 s.
    private string CountWrongTry(int pcId, DateTimeOffset now, string message)
    {
        lock (_tries)
        {
            var fails = (_tries.TryGetValue(pcId, out var t) ? t.Fails : 0) + 1;
            if (fails >= MaxWrongTries)
            {
                _tries[pcId] = (0, now + Cooldown);
                return string.Format(message, MaxWrongTries, MaxWrongTries) + $" Tunggu {Cooldown.TotalSeconds:0} detik.";
            }
            _tries[pcId] = (fails, null);
            return string.Format(message, fails, MaxWrongTries);
        }
    }

    private static LoginResult Fail(string error) => new(false, error);

    private static PendingOrderDto ToDto(PendingOrder o) => new(o.Code, o.Hours, o.Amount, o.ExpiresAtUtc);
}