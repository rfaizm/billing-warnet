using Microsoft.EntityFrameworkCore;
using Warnet.Contracts;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// A computer waiting to be registered (shown in Pengaturan → PC, WITHOUT its code: the code is read on the PC itself).
public sealed record WaitingPc(string MachineName, string Ip, DateTime SinceUtc);

// The number is already used by another computer: the screen offers "Ganti PC NN dengan komputer ini".
public sealed class PcNumberTakenException(int number)
    : InvalidOperationException($"PC {number:00} sudah terdaftar. Pakai nomor lain, atau ganti komputernya.")
{
    public int Number { get; } = number;
}

// Alur 11 pairing (TRD 7.1). A new PC shows a 6-digit code and asks the server (POST /api/pairing/request); the operator
// types that code in Pengaturan → PC with a number and class; the PC then gets its secret key ONCE
// (GET /api/pairing/status). The database keeps only the SHA-256 hash of the key.
public sealed class PairingService(
    IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, WriteLock writeLock,
    HeartbeatMonitor heartbeats, PcLive live, AgentService agents)
{
    private sealed class Pending(string code, string machine, string ip, DateTime createdUtc)
    {
        public string Code { get; } = code;
        public string Machine { get; } = machine;
        public string Ip { get; } = ip;
        public DateTime CreatedUtc { get; } = createdUtc;
        public string? Token { get; set; }
        public int? PcNumber { get; set; }
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, Pending> _pending = [];
    private readonly Dictionary<string, DateTime> _expired = [];                     // old codes: "sudah lewat 10 menit"
    private readonly Dictionary<string, Queue<DateTime>> _requestsByIp = [];          // rate limit for PCs
    private readonly Queue<DateTime> _wrongCodes = new();                             // rate limit for the operator form
    private const int MaxRequestsPerMinute = 10, MaxWrongCodesPerMinute = 5;

    public event Action<int>? Unpaired;   // pcId: tell that PC to forget its key (AgentNotifier)

    // DEV ONLY (Debug build): WARNET_PAIR_CODE_SECONDS=60 to see a code expire quickly.
    public static TimeSpan CodeLifetime =>
#if DEBUG
        int.TryParse(Environment.GetEnvironmentVariable("WARNET_PAIR_CODE_SECONDS"), out var s) && s > 0 ? TimeSpan.FromSeconds(s) :
#endif
        PairingRules.CodeLifetime;

    // ================= the customer PC =================

    public PairingStatus Request(PairingRequest req, string ip)
    {
        var now = Now;
        if (!PairingRules.IsCode(req.Code)) return new PairingStatus(PairingStatus.Unknown);
        var machine = (req.MachineName ?? "").Trim();
        if (machine.Length is 0 or > 64) machine = "PC-" + ip;
        lock (_gate)
        {
            if (!_requestsByIp.TryGetValue(ip, out var q)) _requestsByIp[ip] = q = new Queue<DateTime>();
            while (q.Count > 0 && now - q.Peek() > TimeSpan.FromMinutes(1)) q.Dequeue();
            if (q.Count >= MaxRequestsPerMinute) return new PairingStatus(PairingStatus.Waiting);   // too many: ignored for now
            q.Enqueue(now);
            CleanUp(now);
            // The same computer shows a new code: its old one is no longer valid.
            foreach (var old in _pending.Values.Where(p => p.Machine == machine && p.Ip == ip && p.Code != req.Code && p.Token is null).ToList())
            {
                _pending.Remove(old.Code);
                _expired[old.Code] = now;
            }
            if (_pending.TryGetValue(req.Code, out var existing) && (existing.Machine != machine || existing.Ip != ip))
                return new PairingStatus(PairingStatus.Unknown);   // the same code on another computer (6 digits): it makes a new one
            _pending.TryAdd(req.Code, new Pending(req.Code, machine, ip, now));
            return new PairingStatus(PairingStatus.Waiting);
        }
    }

    // The PC asks every few seconds. The key is given ONCE, then forgotten here.
    public PairingStatus Status(string code)
    {
        var now = Now;
        lock (_gate)
        {
            CleanUp(now);
            if (_pending.TryGetValue(code ?? "", out var p))
            {
                if (p.Token is null) return new PairingStatus(PairingStatus.Waiting);
                _pending.Remove(p.Code);
                return new PairingStatus(PairingStatus.Paired, p.Token, p.PcNumber);
            }
            return _expired.ContainsKey(code ?? "") ? new PairingStatus(PairingStatus.Expired) : new PairingStatus(PairingStatus.Unknown);
        }
    }

    private void CleanUp(DateTime now)
    {
        foreach (var p in _pending.Values.Where(p => p.Token is null && now - p.CreatedUtc >= CodeLifetime).ToList())
        {
            _pending.Remove(p.Code);
            _expired[p.Code] = now;
        }
        // a paired key not picked up within the lifetime is dropped (the PC is told to try again)
        foreach (var p in _pending.Values.Where(p => p.Token is not null && now - p.CreatedUtc >= CodeLifetime * 2).ToList()) _pending.Remove(p.Code);
        foreach (var old in _expired.Where(e => now - e.Value > TimeSpan.FromHours(1)).Select(e => e.Key).ToList()) _expired.Remove(old);
    }

    // ================= Pengaturan → PC =================

    public IReadOnlyList<WaitingPc> Waiting()
    {
        lock (_gate)
        {
            CleanUp(Now);
            return _pending.Values.Where(p => p.Token is null).OrderBy(p => p.CreatedUtc)
                .Select(p => new WaitingPc(p.Machine, p.Ip, p.CreatedUtc)).ToList();
        }
    }

    public sealed record RegisteredPc(int PcId, int Number, int ClassId, string ClassName, string? MachineName, DateTime? PairedAtUtc);

    public async Task<IReadOnlyList<RegisteredPc>> RegisteredAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var classes = await db.PcClasses.ToDictionaryAsync(c => c.Id, c => c.Name);
        return (await db.Pcs.Where(p => p.Registered).OrderBy(p => p.Number).ToListAsync())
            .Select(p => new RegisteredPc(p.Id, p.Number, p.PcClassId, classes[p.PcClassId], p.MachineName, p.PairedAtUtc)).ToList();
    }

    // The cashier PC's LAN address(es) to type into a customer PC. Likely one first: a wired / Wi-Fi adapter that is up,
    // has a gateway and a private address; virtual adapters (VirtualBox, Hyper-V, VPN) last.
    public static IReadOnlyList<string> LanAddresses()
    {
        var list = new List<(string Ip, int Score)>();
        foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up
                || nic.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
            var props = nic.GetIPProperties();
            var name = (nic.Name + " " + nic.Description).ToLowerInvariant();
            var isVirtual = new[] { "virtual", "vethernet", "vmware", "hyper-v", "vpn", "tap", "loopback", "bluetooth" }.Any(name.Contains);
            foreach (var a in props.UnicastAddresses.Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork))
            {
                var ip = a.Address.ToString();
                if (ip.StartsWith("169.254.")) continue;
                var score = (isVirtual ? 0 : 4) + (props.GatewayAddresses.Count > 0 ? 2 : 0)
                    + (nic.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Ethernet ? 1 : 0)
                    + (ip.StartsWith("192.168.") || ip.StartsWith("10.") || ip.StartsWith("172.") ? 1 : 0);
                list.Add((ip, score));
            }
        }
        return list.OrderByDescending(x => x.Score).Select(x => x.Ip).Distinct().ToList();
    }

    public async Task<int> NextFreeNumberAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var used = (await db.Pcs.Where(p => p.Registered).Select(p => p.Number).ToListAsync()).ToHashSet();
        return Enumerable.Range(PairingRules.MinNumber, PairingRules.MaxNumber).FirstOrDefault(n => !used.Contains(n), PairingRules.MaxNumber);
    }

    // "DAFTARKAN". replace = "Ganti PC NN dengan komputer ini" (after a confirm): class and history stay,
    // the old computer's key stops working at once. Everything is checked again here (the confirm box may be old).
    public async Task<string> PairAsync(OperatorSession op, string? code, int number, int classId, bool replace = false)
    {
        var who = Who(op);
        var now = Now;
        Pending pending;
        lock (_gate)
        {
            CleanUp(now);
            while (_wrongCodes.Count > 0 && now - _wrongCodes.Peek() > TimeSpan.FromMinutes(1)) _wrongCodes.Dequeue();
            if (_wrongCodes.Count >= MaxWrongCodesPerMinute) throw new InvalidOperationException("Terlalu banyak kode salah. Tunggu 1 menit.");
            if (!PairingRules.IsCode(code)) throw new InvalidOperationException("Kode harus 6 angka.");
            if (!_pending.TryGetValue(code!, out pending!) || pending.Token is not null)
            {
                _wrongCodes.Enqueue(now);
                throw new InvalidOperationException(_expired.ContainsKey(code!) ? PairingRules.ExpiredCode : PairingRules.WrongCode);
            }
        }
        if (PairingRules.NumberError(number) is { } numberError) throw new InvalidOperationException(numberError);

        int? oldPcId = null;
        string token;
        using (await writeLock.EnterAsync())
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            if (!await db.PcClasses.AnyAsync(c => c.Id == classId)) throw new InvalidOperationException("Pilih kelas.");
            var pc = await db.Pcs.SingleOrDefaultAsync(p => p.Number == number);
            if (pc is { Registered: true })
            {
                if (!replace) throw new PcNumberTakenException(number);
                if (await BusyReasonAsync(db, pc) is { } busy) throw new InvalidOperationException(busy);
                oldPcId = pc.Id;
                classId = pc.PcClassId;   // "Ganti komputer": the class stays
            }
            lock (_gate)
                if (!_pending.ContainsKey(pending.Code) || pending.Token is not null) throw new InvalidOperationException(PairingRules.ExpiredCode);
            token = PairingRules.NewToken();
            if (pc is null) db.Pcs.Add(pc = Pc.New(number, classId));
            pc.Pair(PairingRules.Hash(token), pending.Machine, classId, now);
            await db.SaveChangesAsync();
            var cls = await db.PcClasses.Where(c => c.Id == classId).Select(c => c.Name).SingleAsync();
            db.PcActionLogs.Add(new PcActionLog(pc.Id, now, who.Id, oldPcId is null ? "PC didaftarkan" : "Komputer diganti", $"{pending.Machine} ({pending.Ip}) · {cls}"));
            db.AuditLogs.Add(new AuditLog(now, who.Id, AuditActions.PcPaired,
                $"PC {number:00} {(oldPcId is null ? "didaftarkan" : "diganti")}: {pending.Machine} ({pending.Ip}), {cls}"));
            await db.SaveChangesAsync();
        }
        lock (_gate) { pending.Token = token; pending.PcNumber = number; }
        if (oldPcId is { } id) { heartbeats.Forget(id); Unpaired?.Invoke(id); }
        return replace ? $"PC {number:00} sekarang memakai komputer {pending.Machine}." : $"PC {number:00} terdaftar. Sudah muncul di Dashboard.";
    }

    public async Task<string> ChangeClassAsync(OperatorSession op, int pcId, int classId)
    {
        var who = Who(op);
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var pc = await db.Pcs.SingleAsync(p => p.Id == pcId && p.Registered);
        if (pc.PcClassId == classId) return "";
        if (await BusyReasonAsync(db, pc) is { } busy) throw new InvalidOperationException(busy);
        var cls = await db.PcClasses.SingleOrDefaultAsync(c => c.Id == classId) ?? throw new InvalidOperationException("Pilih kelas.");
        pc.ChangeClass(classId);
        db.PcActionLogs.Add(new PcActionLog(pc.Id, Now, who.Id, "Kelas diubah", cls.Name));
        db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.PcPaired, $"PC {pc.Number:00}: kelas diubah ke {cls.Name}"));
        await db.SaveChangesAsync();
        return $"PC {pc.Number:00} sekarang {cls.Name}.";
    }

    // "Lepas": the key stops working, the PC shows "Belum terdaftar" again. History and reports stay; the number is free.
    public async Task<string> ReleaseAsync(OperatorSession op, int pcId)
    {
        var who = Who(op);
        int number;
        using (await writeLock.EnterAsync())
        {
            await using var db = await dbFactory.CreateDbContextAsync();
            var pc = await db.Pcs.SingleAsync(p => p.Id == pcId && p.Registered);
            if (await BusyReasonAsync(db, pc) is { } busy) throw new InvalidOperationException(busy);
            number = pc.Number;
            pc.Release();
            db.PcActionLogs.Add(new PcActionLog(pc.Id, Now, who.Id, "PC dilepas", null));
            db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.PcPaired, $"PC {pc.Number:00} dilepas"));
            await db.SaveChangesAsync();
        }
        heartbeats.Forget(pcId);
        Unpaired?.Invoke(pcId);
        return $"PC {number:00} dilepas.";
    }

    // Why this PC cannot be replaced / released / change class right now (null = it can).
    public async Task<string?> BusyReasonAsync(WarnetDbContext db, Pc pc)
    {
        var now = Now;
        if (await db.Sessions.AnyAsync(s => s.PcId == pc.Id && s.State != SessionState.Ended) || agents.HasMemberOnScreen(pc.Id))
            return $"PC {pc.Number:00} sedang dipakai. Tunggu sampai kosong.";
        if (await db.QueueEntries.AnyAsync(e => e.PcId == pc.Id && (e.Status == QueueStatus.Called || e.Status == QueueStatus.Arrived)))
            return $"PC {pc.Number:00} sedang ditahan untuk antrean. Lepas dulu di menu Antrean.";
        if (live.IsRestarting(pc.Id)) return $"PC {pc.Number:00} sedang restart. Tunggu sebentar.";
        if (await db.PendingOrders.AnyAsync(o => o.PcId == pc.Id && o.Status == OrderStatus.Pending && o.ExpiresAtUtc > now)
            || await db.Payments.AnyAsync(p => p.PcId == pc.Id && p.Status == PaymentStatus.Pending))
            return $"PC {pc.Number:00} masih punya pesanan / pembayaran yang terbuka.";
        return null;
    }

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private static Operator Who(OperatorSession op) =>
        op is { Operator: { } o, Shift: not null } ? o : throw new InvalidOperationException("Login dan buka shift dulu.");
}
