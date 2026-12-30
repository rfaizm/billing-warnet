using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// One row on the operator "Member" page.
public sealed record MemberRow(
    int Id, string Username, DateTime CreatedAtUtc, bool MustChangePassword,
    IReadOnlyDictionary<SeatClass, long> MinutesByClass, DateTime? NearestExpiryUtc, int? PlayingOnPcNumber, string? FullName = null);

// Pindahan: hours carried over in Data Awal (Alur 12), shown with a tag.
public sealed record MemberBatchRow(string ClassName, string PackageName, long MinutesLeft, DateTime ExpiresAtUtc, bool UsedFirst, bool Pindahan = false);

// Members: the feature switch, list, password reset (operator), password change (member).
public sealed class MemberService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time)
{
    // ---- Feature switch (default ON) ----

    public static async Task<bool> FeatureOnAsync(WarnetDbContext db) =>
        await db.Settings.Where(s => s.Key == Setting.MemberFeatureEnabled).Select(s => s.Value).SingleOrDefaultAsync() != "false";

    public async Task<bool> FeatureOnAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await FeatureOnAsync(db);
    }

    // Switching OFF is refused while any member still has usable hours. Accounts and hours are kept.
    public async Task SetFeatureAsync(OperatorSession op, bool on)
    {
        var who = op.Operator ?? throw new InvalidOperationException("Operator belum login.");
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var withHours = on ? 0 : await db.HourBatches.Where(b => b.MemberId != null && b.MinutesBalance > 0 && b.ExpiresAtUtc > now)
            .Select(b => b.MemberId).Distinct().CountAsync();
        if (withHours > 0) throw new InvalidOperationException($"Masih ada {withHours} member yang punya sisa jam.");

        var setting = await db.Settings.SingleOrDefaultAsync(s => s.Key == Setting.MemberFeatureEnabled);
        if (setting is null) db.Settings.Add(new Setting(Setting.MemberFeatureEnabled, on ? "true" : "false"));
        else setting.Set(on ? "true" : "false");
        db.AuditLogs.Add(new AuditLog(now, who.Id, AuditActions.SettingChanged, $"Fitur member = {(on ? "ON" : "OFF")}"));
        await db.SaveChangesAsync();
    }

    // ---- Login check (used by the PC) ----

    public async Task<Member?> CheckLoginAsync(string username, string password)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var name = MemberRules.Normalize(username);
        var member = await db.Members.SingleOrDefaultAsync(m => m.Username == name && m.Status == MemberStatus.Active);
        return member is not null && SaleService.MemberPasswordMatches(member, password) ? member : null;
    }

    public async Task ChangePasswordAsync(int memberId, string password, string repeat)
    {
        if (MemberRules.PasswordError(password, repeat) is { } error) throw new InvalidOperationException(error);
        await using var db = await dbFactory.CreateDbContextAsync();
        var member = await db.Members.SingleAsync(m => m.Id == memberId);
        member.ChangePassword(SaleService.HashMemberPassword(password));
        member.MarkLoggedIn(time.GetUtcNow().UtcDateTime);   // Alur 12: the first login is complete
        db.AuditLogs.Add(new AuditLog(time.GetUtcNow().UtcDateTime, null, AuditActions.MemberPasswordChanged, $"member {member.Username}"));
        await db.SaveChangesAsync();
    }

    // Operator "Reset password": 4-digit temporary password, shown ONCE. The audit log never has the password.
    public async Task<string> ResetPasswordAsync(OperatorSession op, int memberId)
    {
        var who = op.Operator ?? throw new InvalidOperationException("Operator belum login.");
        await using var db = await dbFactory.CreateDbContextAsync();
        var member = await db.Members.SingleAsync(m => m.Id == memberId);
        var temp = RandomNumberGenerator.GetInt32(0, 10_000).ToString("D4");
        member.ResetPassword(SaleService.HashMemberPassword(temp));
        db.AuditLogs.Add(new AuditLog(time.GetUtcNow().UtcDateTime, who.Id, AuditActions.MemberPasswordReset,
            $"member {member.Username}, oleh {who.DisplayName}"));
        await db.SaveChangesAsync();
        return temp;
    }

    // ---- Lists for the operator ----

    public async Task<IReadOnlyList<MemberRow>> ListAsync(string? search = null)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var q = MemberRules.Normalize(search);
        // Alur 12: the customer name (Data Awal) is searched too. Accounts freed by a void are not listed.
        var members = await db.Members.Where(m => m.Status == MemberStatus.Active || !m.Username.Contains("#batal"))
            .Where(m => q == "" || m.Username.Contains(q) || (m.FullName != null && m.FullName.ToLower().Contains(q)))
            .OrderBy(m => m.Username).ToListAsync();
        var classes = await db.PcClasses.ToDictionaryAsync(c => c.Id, c => c.Kind);
        var ids = members.Select(m => m.Id).ToList();
        var batches = await db.HourBatches
            .Where(b => b.MemberId != null && ids.Contains(b.MemberId.Value) && b.MinutesBalance > 0 && b.ExpiresAtUtc > now)
            .ToListAsync();
        var playing = await db.Sessions.Where(s => s.MemberId != null && s.State != SessionState.Ended)
            .Join(db.Pcs, s => s.PcId, p => p.Id, (s, p) => new { s.MemberId, p.Number })
            .ToDictionaryAsync(x => x.MemberId!.Value, x => x.Number);

        return members.Select(m =>
        {
            var mine = batches.Where(b => b.MemberId == m.Id).ToList();
            var byClass = Enum.GetValues<SeatClass>().ToDictionary(k => k,
                k => (long)mine.Where(b => classes[b.PcClassId] == k).Sum(b => b.MinutesBalance));
            return new MemberRow(m.Id, m.Username, m.CreatedAtUtc, m.MustChangePassword, byClass,
                mine.Count == 0 ? null : mine.Min(b => b.ExpiresAtUtc),
                playing.TryGetValue(m.Id, out var pc) ? pc : null, m.FullName);
        }).ToList();
    }

    // Active packages of a member (all classes, or one class), soonest expiry first.
    public async Task<IReadOnlyList<MemberBatchRow>> BatchesAsync(int memberId, int? pcClassId = null)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var names = await db.PcClasses.ToDictionaryAsync(c => c.Id, c => c.Name);
        var list = await db.HourBatches
            .Where(b => b.MemberId == memberId && b.MinutesBalance > 0 && b.ExpiresAtUtc > now
                && (pcClassId == null || b.PcClassId == pcClassId))
            .OrderBy(b => b.ExpiresAtUtc).ThenBy(b => b.PurchasedAtUtc)
            .ToListAsync();
        var firstPerClass = list.GroupBy(b => b.PcClassId).Select(g => g.First().Id).ToHashSet();
        return list.Select(b => new MemberBatchRow(names[b.PcClassId], b.PackageName, b.MinutesBalance, b.ExpiresAtUtc,
            firstPerClass.Contains(b.Id), b.Source == BatchSource.Pindahan)).ToList();
    }

#if DEBUG
    // DEV DATA ONLY (Debug build, empty member table): nanda/1234 and sari/1234 with some hours.
    public static void AddDemoMembers(IDbContextFactory<WarnetDbContext> factory, DateTime nowUtc)
    {
        using var db = factory.CreateDbContext();
        if (db.Members.Any()) return;
        var nanda = new Member("nanda", SaleService.HashMemberPassword("1234"), nowUtc);
        var sari = new Member("sari", SaleService.HashMemberPassword("1234"), nowUtc);
        db.Members.AddRange(nanda, sari);
        db.SaveChanges();
        const int regular = 1, premium = 2;
        db.HourBatches.AddRange(
            HourBatch.DevSeed(nanda.Id, regular, 10, 3 * 60 + 20, nowUtc.AddHours(30), nowUtc),
            HourBatch.DevSeed(nanda.Id, regular, 100, 62 * 60, nowUtc.AddDays(18), nowUtc),
            HourBatch.DevSeed(nanda.Id, premium, 5, 2 * 60, nowUtc.AddHours(10), nowUtc),
            HourBatch.DevSeed(sari.Id, premium, 100, 40 * 60, nowUtc.AddDays(25), nowUtc));
        db.SaveChanges();
    }
#endif
}
