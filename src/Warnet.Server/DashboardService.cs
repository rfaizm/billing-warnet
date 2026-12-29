using Microsoft.EntityFrameworkCore;
using Warnet.Contracts;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

public enum PcStatus { Kosong, Dipakai, MasaTenggang, Offline }

// One card on the Dashboard PC.
public sealed record PcCard(
    int PcId, int Number, int PcClassId, string ClassName, SeatClass Kind, PcStatus Status,
    string? UserLabel, long SecondsLeft, int GraceSecondsLeft, int? SessionId, bool Online = true,
    bool Paused = false, bool Restarting = false, bool NeedsCheck = false, bool PoweredOff = false,
    bool Waiting = false, bool Waking = false, bool TooLong = false, bool MacKnown = false, QueueItem? Hold = null, bool Released = false,
    DisconnectInfo? Lost = null,   // Alur 10: the PC lost its connection during a session ("Terputus" / "Perlu keputusan")
    string? AgentVersion = null)   // Alur 11: version the PC agent reported (null = unknown / not connected)
{
    // The PC runs another version than this operator app: small yellow badge on the card.
    public bool VersionDiffers => AgentVersion is not null && AppVersion.Compare(AgentVersion, AppVersion.Text) != 0;

    // Extra word on the card (Alur 6): "Restart…", "Dijeda", "Perlu dicek", "Dimatikan" (by the operator),
    // Alur 6d: "Menunggu menyala" / "Tidak menyala" (sesi tunggu), "Menyala…" / "Tidak merespons" (Nyalakan PC).
    // Alur 9: "Ditahan" = held for someone in the queue.
    public string? Flag =>
        Lost is not null ? (Lost.NeedsDecision ? "Perlu keputusan" : "Terputus")
        : Hold is not null ? "Ditahan"
        : Waiting ? (TooLong ? "Tidak menyala" : "Menunggu menyala")
        : Restarting ? "Restart…" : Paused ? "Dijeda" : NeedsCheck ? "Perlu dicek"
        : Waking ? (TooLong ? "Tidak merespons" : "Menyala…")
        : PoweredOff ? "Dimatikan" : null;
}

// Dashboard filter: does a PC card match status + class + search? (null = "Semua")
// The counts on the filter buttons use the same rule, so they always match the grid.
public static class PcFilter
{
    public static bool Matches(PcCard c, PcStatus? status, SeatClass? kind, string? search)
    {
        if (status is not null && c.Status != status) return false;
        if (status == PcStatus.Kosong && c.Hold is not null) return false;   // Alur 9: a held PC is not "Kosong"
        if (kind is not null && c.Kind != kind) return false;
        // "7", "07" -> PC 07. "2" -> PC 02, 12, 20, 21...
        var q = search?.Trim() ?? "";
        return q.Length == 0 || c.Number.ToString("00").Contains(q);
    }
}

// Data for the Dashboard and the package picker. Read only.
public sealed class DashboardService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, HeartbeatMonitor heartbeats, PcLive? live = null, QueueService? queue = null,
    ConnectionService? connection = null)
{
    public async Task<IReadOnlyList<PcClass>> GetClassesAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.PcClasses.OrderBy(c => c.Id).ToListAsync();
    }

    public async Task<IReadOnlyList<Package>> GetPackagesAsync(int pcClassId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Packages.Where(p => p.PcClassId == pcClassId && p.Active).OrderBy(p => p.Hours).ToListAsync();
    }

    // All 24 PCs with status and time left. A PC without heartbeat for 15 s is Offline.
    public async Task<IReadOnlyList<PcCard>> GetCardsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var classes = await db.PcClasses.ToDictionaryAsync(c => c.Id);
        var pcs = await db.Pcs.Where(p => p.Registered).OrderBy(p => p.Number).ToListAsync();   // Alur 11: released numbers are not shown
        var sessions = await db.Sessions.Where(s => s.State != SessionState.Ended).ToDictionaryAsync(s => s.PcId);

        var cards = new List<PcCard>();
        var q = queue?.Snapshot;   // Alur 9: made once per second by the queue, no extra query here
        foreach (var pc in pcs)
        {
            var cls = classes[pc.PcClassId];
            var off = live?.IsOff(pc.Id) == true;
            var restarting = live?.IsRestarting(pc.Id) == true;
            var online = heartbeats.IsOnline(pc.Id) && !off;
            if (!sessions.TryGetValue(pc.Id, out var s))
            {
                var waking = !online && live?.IsWaking(pc.Id) == true;
                cards.Add(new PcCard(pc.Id, pc.Number, cls.Id, cls.Name, cls.Kind, online ? PcStatus.Kosong : PcStatus.Offline,
                    null, 0, 0, null, online, false, restarting, pc.NeedsCheck, off,
                    Waking: waking, TooLong: waking && live!.WakeTooLong(pc.Id), MacKnown: pc.MacAddress is not null,
                    Hold: q?.HoldOn(pc.Id), Released: q?.ReleasedPcIds.Contains(pc.Id) == true, AgentVersion: live?.VersionOf(pc.Id)));
                continue;
            }

            var batches = await SaleService.BatchesOfAsync(db, s, pc.PcClassId);
            var label = s.TicketId is { } tid
                ? "Tiket " + await db.GuestTickets.Where(t => t.Id == tid).Select(t => t.Code).SingleAsync()
                : s.MemberId is { } mid
                    ? "Member " + await db.Members.Where(m => m.Id == mid).Select(m => m.Username).SingleAsync()
                    : "Tamu";
            var status = s.State == SessionState.Grace ? PcStatus.MasaTenggang : PcStatus.Dipakai;
            cards.Add(new PcCard(pc.Id, pc.Number, cls.Id, cls.Name, cls.Kind, status, label,
                s.SecondsLeft(batches, now), s.GraceSecondsLeft(now), s.Id, online,
                s.Paused == PauseKind.Operator, restarting, pc.NeedsCheck, off,
                Waiting: s.IsWaiting, TooLong: s.IsWaiting && now - s.StartedAtUtc >= WakeOnLanPacket.WaitLimit,
                MacKnown: pc.MacAddress is not null, Lost: connection?.Info(s, now), AgentVersion: live?.VersionOf(pc.Id)));
        }
        return cards;
    }
}
