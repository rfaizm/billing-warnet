using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Warnet.Contracts;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server.Tests;

// Alur 11: first setup, pairing, Pengaturan (prices, rules, operators), backup + restore.
public class Alur11Tests
{
    private static SetupData GoodSetup(DateOnly today, string? key = null) =>
        new("Faiz", "faiz", "rahasia", "rahasia", "135790", "135790", today, key, false, Path.Combine(Path.GetTempPath(), "warnet-bk-" + Guid.NewGuid().ToString("N")));

    // ================= setup wizard =================

    [Fact]
    public void Wizard_steps_check_what_was_typed()
    {
        using var t = new TestDb(seed: false);
        var today = t.Setup.Today;
        var good = GoodSetup(today);
        for (var step = 1; step <= 6; step++) Assert.Null(t.Setup.StepError(step, good));
        Assert.NotNull(t.Setup.StepError(1, good with { Username = "Fa iz" }));
        Assert.NotNull(t.Setup.StepError(1, good with { Username = "fa" }));
        Assert.NotNull(t.Setup.StepError(1, good with { PasswordRepeat = "lain" }));
        Assert.NotNull(t.Setup.StepError(1, good with { Password = "abc", PasswordRepeat = "abc" }));
        Assert.NotNull(t.Setup.StepError(2, good with { Pin = "123456", PinRepeat = "123456" }));
        Assert.NotNull(t.Setup.StepError(2, good with { Pin = "777777", PinRepeat = "777777" }));
        Assert.NotNull(t.Setup.StepError(2, good with { Pin = "654321", PinRepeat = "654321" }));
        Assert.NotNull(t.Setup.StepError(2, good with { PinRepeat = "135791" }));
        Assert.NotNull(t.Setup.StepError(3, good with { GoLive = today.AddDays(32) }));
        Assert.Null(t.Setup.StepError(3, good with { GoLive = today.AddDays(31) }));
        Assert.Null(t.Setup.StepError(5, good with { MidtransKey = "" }));   // skipped
    }

    [Fact]
    public async Task Setup_saves_everything_once_and_frees_the_default_pcs()
    {
        using var t = new TestDb(seed: false);
        Assert.True(await t.Setup.IsNeededAsync());
        await t.Setup.CompleteAsync(GoodSetup(t.Setup.Today));
        Assert.False(await t.Setup.IsNeededAsync());
        Assert.NotNull(await t.Operators.LoginAsync("faiz", "rahasia"));
        Assert.True(await t.Db().Settings.AnyAsync(s => s.Key == Setting.OwnerPinHash && s.Value != "135790"));
        using var db = t.Db();
        Assert.Equal(0, await db.Pcs.CountAsync(p => p.Registered));   // nothing paired yet: "Belum ada PC"
        Assert.Single(db.AuditLogs.Where(a => a.Action == AuditActions.SetupDone));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Setup.CompleteAsync(GoodSetup(t.Setup.Today) with { Username = "lain" }));
    }

    [Fact]
    public async Task Setup_with_a_bad_value_saves_nothing()
    {
        using var t = new TestDb(seed: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Setup.CompleteAsync(GoodSetup(t.Setup.Today) with { Pin = "111111", PinRepeat = "111111" }));
        using var db = t.Db();
        Assert.False(await db.Operators.AnyAsync());
        Assert.False(await db.Settings.AnyAsync(s => s.Key == Setting.OwnerPinHash));
        Assert.Equal(24, await db.Pcs.CountAsync(p => p.Registered));
    }

    // ================= pairing =================

    private static async Task<(string Token, PairingStatus Status)> PairAsync(TestDb t, OperatorSession op, string code, int number, int classId = 1,
        string machine = "PC-BARU", string ip = "192.168.1.50", bool replace = false)
    {
        t.Pairing.Request(new PairingRequest(code, machine), ip);
        await t.Pairing.PairAsync(op, code, number, classId, replace);
        var status = t.Pairing.Status(code);
        return (status.Token!, status);
    }

    [Fact]
    public async Task Pairing_gives_the_key_once_and_stores_only_its_hash()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        t.Pairing.Request(new PairingRequest("482913", "KOMPUTER-A"), "192.168.1.30");
        var waiting = Assert.Single(t.Pairing.Waiting());
        Assert.Equal("KOMPUTER-A", waiting.MachineName);
        Assert.Equal(PairingStatus.Waiting, t.Pairing.Status("482913").Status);

        await t.Pairing.PairAsync(op, "482913", 30, 2);
        var first = t.Pairing.Status("482913");
        Assert.Equal(PairingStatus.Paired, first.Status);
        Assert.Equal(30, first.PcNumber);
        Assert.Equal(PairingStatus.Unknown, t.Pairing.Status("482913").Status);   // only once
        Assert.Empty(t.Pairing.Waiting());

        using var db = t.Db();
        var pc = await db.Pcs.SingleAsync(p => p.Number == 30);
        Assert.Equal(PairingRules.Hash(first.Token!), pc.TokenHash);
        Assert.NotEqual(first.Token, pc.TokenHash);
        Assert.Equal(2, pc.PcClassId);
        Assert.Equal(pc.Id, await t.Agents.HelloAsync(new AgentHello(0, "", null, first.Token)));
    }

    [Fact]
    public async Task Wrong_code_and_old_code_have_their_own_message()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        t.Pairing.Request(new PairingRequest("111222", "KOMPUTER-A"), "192.168.1.30");
        var wrong = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Pairing.PairAsync(op, "999999", 30, 1));
        Assert.Equal(PairingRules.WrongCode, wrong.Message);

        t.Time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        var old = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Pairing.PairAsync(op, "111222", 30, 1));
        Assert.Equal(PairingRules.ExpiredCode, old.Message);
        Assert.Equal(PairingStatus.Expired, t.Pairing.Status("111222").Status);   // the PC makes a new code
    }

    [Fact]
    public async Task Too_many_wrong_codes_wait_a_minute()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        for (var i = 0; i < 5; i++) await Assert.ThrowsAsync<InvalidOperationException>(() => t.Pairing.PairAsync(op, $"10000{i}", 30, 1));
        t.Pairing.Request(new PairingRequest("222333", "KOMPUTER-A"), "192.168.1.30");
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Pairing.PairAsync(op, "222333", 30, 1));
        Assert.Contains("Tunggu 1 menit", ex.Message);
        t.Time.Advance(TimeSpan.FromSeconds(61));
        await t.Pairing.PairAsync(op, "222333", 30, 1);
    }

    [Fact]
    public async Task Number_in_use_is_refused_then_replace_keeps_class_and_revokes_the_old_key()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var (oldToken, _) = await PairAsync(t, op, "100001", 40, classId: 3, machine: "LAMA");
        var unpaired = new List<int>();
        t.Pairing.Unpaired += unpaired.Add;

        t.Pairing.Request(new PairingRequest("100002", "BARU"), "192.168.1.51");
        var taken = await Assert.ThrowsAsync<PcNumberTakenException>(() => t.Pairing.PairAsync(op, "100002", 40, 1));
        Assert.Equal(40, taken.Number);

        await t.Pairing.PairAsync(op, "100002", 40, 1, replace: true);
        var newToken = t.Pairing.Status("100002").Token!;
        using var db = t.Db();
        var pc = await db.Pcs.SingleAsync(p => p.Number == 40);
        Assert.Equal(3, pc.PcClassId);   // class stays
        Assert.Equal("BARU", pc.MachineName);
        Assert.Null(await t.Agents.HelloAsync(new AgentHello(0, "", null, oldToken)));   // old key refused at once
        Assert.Equal(pc.Id, await t.Agents.HelloAsync(new AgentHello(0, "", null, newToken)));
        Assert.Equal([pc.Id], unpaired);
    }

    [Fact]
    public async Task Replace_release_and_class_change_are_refused_while_the_pc_is_in_use()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.StartSession, 1, 2, PcId: 7), 1_000_000);
        await t.Ticker.TickOnceAsync();

        t.Pairing.Request(new PairingRequest("300003", "BARU"), "192.168.1.52");
        var replace = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Pairing.PairAsync(op, "300003", 7, 1, replace: true));
        Assert.Contains("sedang dipakai", replace.Message);
        Assert.Contains("sedang dipakai", (await Assert.ThrowsAsync<InvalidOperationException>(() => t.Pairing.ReleaseAsync(op, 7))).Message);
        Assert.Contains("sedang dipakai", (await Assert.ThrowsAsync<InvalidOperationException>(() => t.Pairing.ChangeClassAsync(op, 7, 2))).Message);
        Assert.Equal(PairingStatus.Waiting, t.Pairing.Status("300003").Status);   // the code is still usable for another number
    }

    [Fact]
    public async Task Release_revokes_the_key_keeps_history_and_frees_the_number()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var (token, _) = await PairAsync(t, op, "400004", 50);
        int pcId;
        using (var db = t.Db()) pcId = (await db.Pcs.SingleAsync(p => p.Number == 50)).Id;
        await t.Pairing.ReleaseAsync(op, pcId);
        Assert.Null(await t.Agents.HelloAsync(new AgentHello(0, "", null, token)));
        using (var db = t.Db())
        {
            var pc = await db.Pcs.SingleAsync(p => p.Id == pcId);
            Assert.False(pc.Registered);
            Assert.Null(pc.TokenHash);
            Assert.True(await db.PcActionLogs.AnyAsync(l => l.PcId == pcId));
        }
        Assert.DoesNotContain(await t.Dashboard.GetCardsAsync(), c => c.PcId == pcId);
        await PairAsync(t, op, "400005", 50, machine: "LAGI");   // the number can be used again
    }

    [Fact]
    public async Task Dev_token_works_only_when_allowed()
    {
        using var t = new TestDb();
        Assert.NotNull(await t.Agents.HelloAsync(new AgentHello(3, AgentService.DevToken)));
        t.Agents.AllowDevToken = false;   // what a Release build does
        Assert.Null(await t.Agents.HelloAsync(new AgentHello(3, AgentService.DevToken)));
        Assert.Null(await t.Agents.HelloAsync(new AgentHello(3, "", null, "not-a-real-key")));
    }

    // ================= Harga =================

    private static async Task<PriceRow> PriceAsync(TestDb t, int classId, int hours) =>
        (await t.Settings.PricesAsync()).Single(p => p.ClassId == classId && p.Hours == hours);

    [Fact]
    public async Task New_price_is_for_new_purchases_only()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var oneHour = await PriceAsync(t, 1, 1);
        var open = await t.Sales.StartQrisAsync(op, new SaleRequest(SaleKind.GuestTicket, 1, 1));
        await t.Settings.SetPackageAsync(op, oneHour.PackageId, oneHour.Price + 1_000, true, null);

        Assert.Equal(oneHour.Price + 1_000, (await t.Sales.QuoteAsync(1, 1)).Price);
        await t.Sales.SimulateQrisPaidAsync(open.Id, "Budi");
        using var db = t.Db();
        Assert.Equal(oneHour.Price, (await db.Payments.SingleAsync(p => p.Id == open.Id)).Amount);   // the open order keeps its price
        Assert.Contains(db.AuditLogs, a => a.Action == AuditActions.SettingChanged && a.Detail!.Contains("Harga"));
    }

    [Fact]
    public async Task Price_must_be_a_multiple_of_500_and_1h_is_always_sold()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var oneHour = await PriceAsync(t, 1, 1);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Settings.SetPackageAsync(op, oneHour.PackageId, 7_250, true, null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Settings.SetPackageAsync(op, oneHour.PackageId, 0, true, null));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Settings.SetPackageAsync(op, oneHour.PackageId, oneHour.Price, false, null));
    }

    [Fact]
    public async Task A_package_not_sold_is_left_out_of_the_price_split()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var five = await PriceAsync(t, 1, 5);
        var one = await PriceAsync(t, 1, 1);
        Assert.Equal(five.Price + one.Price, (await t.Sales.QuoteAsync(1, 6)).Price);
        await t.Settings.SetPackageAsync(op, five.PackageId, five.Price, false, null);
        Assert.Equal(6 * one.Price, (await t.Sales.QuoteAsync(1, 6)).Price);
        Assert.DoesNotContain("5 Jam", (await t.Sales.QuoteAsync(1, 6)).Breakdown);
    }

    [Fact]
    public async Task While_members_are_on_10h_or_100h_must_stay_sold()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Members.SetFeatureAsync(op, true);
        var ten = await PriceAsync(t, 1, 10);
        var hundred = await PriceAsync(t, 1, 100);
        await t.Settings.SetPackageAsync(op, ten.PackageId, ten.Price, false, null);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Settings.SetPackageAsync(op, hundred.PackageId, hundred.Price, false, null));
        Assert.Contains("10 atau 100 Jam", ex.Message);
    }

    [Fact]
    public async Task Validity_is_shared_by_all_classes()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var five = await PriceAsync(t, 1, 5);
        await t.Settings.SetPackageAsync(op, five.PackageId, five.Price, true, 48);
        Assert.Equal(48, (await t.Settings.ValidityAsync())[5]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Settings.SetPackageAsync(op, five.PackageId, five.Price, true, 7));
    }

    // ================= Aturan =================

    [Fact]
    public async Task Member_off_is_refused_with_the_count_of_members_with_hours()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Members.SetFeatureAsync(op, true);
        t.AddMember("nanda", "1234", (1, 120, TimeSpan.FromDays(10)));
        t.AddMember("rara", "1234", (1, 60, TimeSpan.FromDays(10)));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Members.SetFeatureAsync(op, false));
        Assert.Equal("Masih ada 2 member yang punya sisa jam.", ex.Message);
    }

    [Fact]
    public async Task Warnings_need_at_least_one_and_grace_only_from_the_list()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Settings.SetWarningsAsync(op, []));
        await t.Settings.SetWarningsAsync(op, [3, 15]);
        Assert.Equal([15, 3], t.Settings.Warnings);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Settings.SetGraceAsync(op, 45));
        await t.Settings.SetGraceAsync(op, 120);
        Assert.Equal(120, t.Settings.GraceSeconds);
    }

    // ================= Operator =================

    [Fact]
    public async Task Operators_are_unique_never_deleted_and_the_last_or_on_shift_one_stays_active()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Settings.AddOperatorAsync(op, "Citra", "citra", "abcd");
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Settings.AddOperatorAsync(op, "Citra 2", "citra", "abcd"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Settings.AddOperatorAsync(op, "citra", "citra2", "abcd"));

        var budi = t.IdOf("budi");
        Assert.Contains("sedang shift", (await Assert.ThrowsAsync<InvalidOperationException>(() => t.Settings.SetOperatorActiveAsync(op, budi, false))).Message);

        await t.Settings.SetOperatorActiveAsync(op, t.IdOf("andi"), false);
        Assert.Null(await t.Operators.LoginAsync("andi", "1234"));
        Assert.True(await t.Operators.IsInactiveAccountAsync("andi", "1234"));     // "Akun ini sudah nonaktif. Hubungi owner."
        Assert.False(await t.Operators.IsInactiveAccountAsync("andi", "salah"));   // wrong password: the normal message

        await t.Settings.SetOperatorPasswordAsync(op, t.IdOf("citra"), "baru1");
        Assert.NotNull(await t.Operators.LoginAsync("citra", "baru1"));
        using var db = t.Db();
        Assert.DoesNotContain(db.AuditLogs, a => a.Detail != null && (a.Detail.Contains("baru1") || a.Detail.Contains("abcd")));
    }

    [Fact]
    public async Task The_last_active_operator_cannot_be_turned_off()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Settings.SetOperatorActiveAsync(op, t.IdOf("andi"), false);
        await t.ShiftClose.CloseAsync(op, 100_000, null);   // budi no longer on shift
        var session = new OperatorSession(t.Time);
        session.SignIn((await t.Operators.LoginAsync("budi", "1234"))!, (await t.Shifts.OpenAsync(t.IdOf("budi"), 0, zeroConfirmed: true)).Shift!);
        await t.Settings.SetOperatorActiveAsync(session, t.IdOf("andi"), true);
        await t.Settings.SetOperatorActiveAsync(session, t.IdOf("andi"), false);
        using var db = t.Db();
        Assert.Equal(1, await db.Operators.CountAsync(o => o.IsActive));
    }

    // ================= QRIS key =================

    [Fact]
    public async Task Qris_key_is_tested_stored_locked_and_never_logged()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        const string key = "SB-Mid-server-TESTKEY123";
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Qris.SaveAsync(op, key, production: true, confirmProduction: false));
        await t.Qris.SaveAsync(op, key, production: false, confirmProduction: false);
        Assert.True(t.Qris.Status.Configured);
        using (var db = t.Db())
        {
            var stored = (await db.Settings.SingleAsync(s => s.Key == Setting.MidtransKey)).Value;
            Assert.DoesNotContain(key, stored);
            Assert.Equal(key, Dpapi.Unprotect(stored, machine: false));
            Assert.DoesNotContain(db.AuditLogs, a => a.Detail != null && a.Detail.Contains(key));
        }
        // changing the mode needs a key for that mode
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Qris.SaveAsync(op, "", production: true, confirmProduction: true));
        Assert.DoesNotContain(key, t.MidtransClient.Options.ToString());
    }

    [Fact]
    public async Task A_key_that_cannot_be_unlocked_shows_not_set_without_crashing()
    {
        using var t = new TestDb();
        using (var db = t.Db())
        {
            db.Settings.Add(new Setting(Setting.MidtransKey, Convert.ToBase64String(new byte[40])));   // from another computer
            await db.SaveChangesAsync();
        }
        await t.Qris.LoadAsync();
        Assert.True(t.Qris.Status.Unreadable);
        Assert.False(t.Qris.Status.Configured);
        Assert.False(t.MidtransClient.IsConfigured);
    }

    // ================= backup + restore =================

    private sealed class FileDb : IDisposable
    {
        private readonly ServiceProvider _sp;
        public string Path { get; }
        public IDbContextFactory<WarnetDbContext> Factory { get; }
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 21, 3, 0, 0, TimeSpan.Zero));
        public BackupService Backup { get; }

        public FileDb(string folder)
        {
            Path = System.IO.Path.Combine(folder, $"db-{Guid.NewGuid():N}.db");
            _sp = new ServiceCollection().AddDbContextFactory<WarnetDbContext>(o => o.UseSqlite($"Data Source={Path}")).BuildServiceProvider();
            Factory = _sp.GetRequiredService<IDbContextFactory<WarnetDbContext>>();
            using (var db = Factory.CreateDbContext()) db.Database.Migrate();
            Backup = new BackupService(Factory, Time, Path);
        }

        public void Dispose()
        {
            _sp.Dispose();
            SqliteConnection.ClearAllPools();
        }
    }

    private static string NewFolder() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "warnet-a11-" + Guid.NewGuid().ToString("N"))).FullName;

    // A database with an operator, PIN 135790 and one backup in a folder.
    private static async Task<string> MakeBackupAsync(string folder, Action<WarnetDbContext>? extra = null)
    {
        using var source = new FileDb(folder);
        await new OwnerPinService(source.Factory, source.Time).SetAsync("135790");
        using (var db = source.Factory.CreateDbContext())
        {
            db.Operators.Add(new Operator("faiz", "Faiz", OperatorService.HashPassword("rahasia")));
            db.Settings.Add(new Setting(Setting.BackupFolder, Path.Combine(folder, "backup")));
            extra?.Invoke(db);
            await db.SaveChangesAsync();
        }
        Assert.Null(await source.Backup.BackupNowAsync("tes"));
        return Assert.Single(Directory.GetFiles(Path.Combine(folder, "backup")));
    }

    [Fact]
    public async Task Restore_copies_a_good_backup_into_an_empty_database_and_leaves_the_file_alone()
    {
        var folder = NewFolder();
        try
        {
            var file = await MakeBackupAsync(folder);
            var before = File.ReadAllBytes(file);
            var info = BackupService.Describe(file);
            Assert.Null(info.Error);
            Assert.Equal(24, info.Pcs);

            using var target = new FileDb(folder);
            await Assert.ThrowsAsync<InvalidOperationException>(() => target.Backup.RestoreAsync(file, "999999"));   // wrong PIN
            await target.Backup.RestoreAsync(file, "135790");
            using (var db = target.Factory.CreateDbContext()) Assert.True(await db.Operators.AnyAsync(o => o.Username == "faiz"));
            Assert.Equal(before, File.ReadAllBytes(file));
            Assert.True(File.Exists(file));
            // never over existing data
            await Assert.ThrowsAsync<InvalidOperationException>(() => target.Backup.RestoreAsync(file, "135790"));
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task Restore_refuses_a_damaged_file_and_a_newer_version()
    {
        var folder = NewFolder();
        try
        {
            var file = await MakeBackupAsync(folder);
            var damaged = Path.Combine(folder, "warnet-backup-20261220-0400.db");
            var bytes = File.ReadAllBytes(file);
            for (var i = 4096; i < bytes.Length; i += 97) bytes[i] ^= 0x5A;
            File.WriteAllBytes(damaged, bytes);
            var text = Path.Combine(folder, "warnet-backup-20261219-0400.db");
            File.WriteAllText(text, "bukan database");

            var newer = Path.Combine(folder, "warnet-backup-20261218-0400.db");
            File.Copy(file, newer);
            using (var c = new SqliteConnection($"Data Source={newer};Pooling=False"))
            {
                c.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "INSERT INTO __EFMigrationsHistory VALUES ('29990101000000_FromTheFuture', '99.0')";
                cmd.ExecuteNonQuery();
            }

            using var target = new FileDb(folder);
            await Assert.ThrowsAsync<InvalidOperationException>(() => target.Backup.RestoreAsync(damaged, "135790"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => target.Backup.RestoreAsync(text, "135790"));
            Assert.Contains("lebih baru", (await Assert.ThrowsAsync<InvalidOperationException>(() => target.Backup.RestoreAsync(newer, "135790"))).Message);
            using var db = target.Factory.CreateDbContext();
            Assert.False(await db.Operators.AnyAsync());   // still empty
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task Restored_key_from_another_computer_shows_not_set()
    {
        var folder = NewFolder();
        try
        {
            var file = await MakeBackupAsync(folder, db => db.Settings.Add(new Setting(Setting.MidtransKey, Convert.ToBase64String(new byte[64]))));
            using var target = new FileDb(folder);
            await target.Backup.RestoreAsync(file, "135790");
            var midtrans = new MidtransClient(new HttpClient(new FakeMidtrans()), new MidtransOptions(null));
            var qris = new QrisKeyService(target.Factory, target.Time, midtrans, new MidtransOptions(null));
            await qris.LoadAsync();
            Assert.True(qris.Status.Unreadable);
            Assert.False(midtrans.IsConfigured);
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void Old_backups_are_removed_but_only_our_own_files()
    {
        var folder = NewFolder();
        try
        {
            var now = new DateTime(2026, 12, 27, 4, 0, 0);
            string[] ours = [BackupRules.FileName(now.AddDays(-31)), BackupRules.FileName(now.AddDays(-31), 1), BackupRules.FileName(now.AddDays(-29))];
            string[] others = ["warnet-backup-catatan.txt", "data-penting.db", "warnet-backup-20250101-0400.db.bak"];
            foreach (var name in ours.Concat(others)) File.WriteAllText(Path.Combine(folder, name), "x");
            Assert.Equal(2, BackupService.Prune(folder, now));
            var left = Directory.GetFiles(folder).Select(Path.GetFileName).ToHashSet();
            Assert.Contains(ours[2], left);
            foreach (var name in others) Assert.Contains(name, left);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task A_failed_backup_is_saved_and_shown_not_thrown()
    {
        var folder = NewFolder();
        try
        {
            using var source = new FileDb(folder);
            Assert.Equal("Folder backup belum diatur.", await source.Backup.BackupNowAsync("tutup shift"));
            Assert.Equal("Folder backup belum diatur.", source.Backup.State.LastError);
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(folder, recursive: true); }
    }

    // ================= saved validity / sold packages on every screen (fix) =================

    [Fact]
    public async Task Pc_registration_cards_show_the_saved_validity()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var ten = await PriceAsync(t, 1, 10);
        await t.Settings.SetPackageAsync(op, ten.PackageId, 66_000, true, 72);
        var hundred = await PriceAsync(t, 1, 100);
        await t.Settings.SetPackageAsync(op, hundred.PackageId, hundred.Price, true, 1440);
        var cards = await t.Agents.GetRegisterPricesAsync(1);
        Assert.Equal("72 jam", cards.Single(c => c.Hours == 10).Validity);
        Assert.Equal(66_000, cards.Single(c => c.Hours == 10).Price);
        Assert.Equal("60 hari", cards.Single(c => c.Hours == 100).Validity);
    }

    [Fact]
    public async Task Unsold_package_is_not_marked_or_used_on_the_pc_and_the_ticket()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var five = await PriceAsync(t, 1, 5);
        await t.Settings.SetPackageAsync(op, five.PackageId, five.Price, false, null);
        var buttons = await t.Agents.GetPricesAsync(1);
        Assert.False(buttons.Single(b => b.Hours == 5).IsPackage);
        Assert.True(buttons.Single(b => b.Hours == 10).IsPackage);
        var sale = await t.Sales.PayCashAsync(op, new SaleRequest(SaleKind.GuestTicket, 1, 6), 100_000);
        Assert.DoesNotContain("5 Jam", sale.Ticket!.PackageText);   // not "6 Jam (5 Jam + 1 Jam)"
    }

    [Fact]
    public async Task An_empty_server_does_not_count_as_set_up_so_pcs_keep_their_key()
    {
        using var t = new TestDb(seed: false);
        Assert.False(await t.Agents.IsSetUpAsync());   // AgentHub answers "belum siap", not "unpaired"
        await t.Setup.CompleteAsync(GoodSetup(t.Setup.Today));
        Assert.True(await t.Agents.IsSetUpAsync());
    }

    // ================= pictures in the backup (fix) =================

    private static void Picture(string root, string relative, byte[]? bytes = null)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes ?? [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3]);
    }

    [Fact]
    public async Task Backup_takes_the_pictures_and_restore_brings_them_back()
    {
        var folder = NewFolder();
        var newPc = NewFolder();
        try
        {
            Picture(folder, @"banner\banner-aaa.png");
            Picture(folder, @"product-photos\bbb.jpg");
            Picture(folder, @"product-photos\t\bbb.jpg");
            Picture(folder, @"product-photos\rusak.jpg", [1, 2, 3]);   // damaged: copied as it is, the screen shows the icon
            var file = await MakeBackupAsync(folder);
            var media = Path.Combine(Path.GetDirectoryName(file)!, BackupRules.MediaFolderName(Path.GetFileName(file)));
            Assert.True(File.Exists(Path.Combine(media, @"banner\banner-aaa.png")));
            Assert.True(File.Exists(Path.Combine(media, @"product-photos\t\bbb.jpg")));
            var before = Directory.GetFiles(media, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllBytes);

            using var target = new FileDb(newPc);   // "another computer": its own data folder
            await target.Backup.RestoreAsync(file, "135790");
            Assert.True(File.Exists(Path.Combine(newPc, @"banner\banner-aaa.png")));
            Assert.True(File.Exists(Path.Combine(newPc, @"product-photos\bbb.jpg")));
            Assert.True(File.Exists(Path.Combine(newPc, @"product-photos\t\bbb.jpg")));
            Assert.True(File.Exists(Path.Combine(newPc, @"product-photos\rusak.jpg")));
            foreach (var (path, bytes) in before) Assert.Equal(bytes, File.ReadAllBytes(path));   // the backup is not changed
            Assert.Null(BackupService.Describe(file).Error);
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(file)!).Where(f => f.EndsWith("-wal") || f.EndsWith("-shm")));   // nothing added beside it
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(folder, recursive: true); Directory.Delete(newPc, recursive: true); }
    }

    [Fact]
    public async Task An_older_backup_without_pictures_still_restores()
    {
        var folder = NewFolder();
        var newPc = NewFolder();
        try
        {
            var file = await MakeBackupAsync(folder);
            var media = Path.Combine(Path.GetDirectoryName(file)!, BackupRules.MediaFolderName(Path.GetFileName(file)));
            if (Directory.Exists(media)) Directory.Delete(media, recursive: true);   // a backup made before pictures were copied
            using var target = new FileDb(newPc);
            await target.Backup.RestoreAsync(file, "135790");
            using var db = target.Factory.CreateDbContext();
            Assert.True(await db.Operators.AnyAsync());
            Assert.False(Directory.Exists(Path.Combine(newPc, "product-photos")));
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(folder, recursive: true); Directory.Delete(newPc, recursive: true); }
    }

    [Fact]
    public async Task A_picture_that_cannot_be_read_does_not_fail_the_backup()
    {
        var folder = NewFolder();
        try
        {
            Picture(folder, @"product-photos\ok.jpg");
            Picture(folder, @"product-photos\terkunci.jpg");
            string file;
            using (new FileStream(Path.Combine(folder, @"product-photos\terkunci.jpg"), FileMode.Open, FileAccess.Read, FileShare.None))
                file = await MakeBackupAsync(folder);
            var media = Path.Combine(Path.GetDirectoryName(file)!, BackupRules.MediaFolderName(Path.GetFileName(file)));
            Assert.True(File.Exists(Path.Combine(media, @"product-photos\ok.jpg")));
            Assert.False(File.Exists(Path.Combine(media, @"product-photos\terkunci.jpg")));
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void Old_picture_folders_are_removed_but_only_our_own()
    {
        var folder = NewFolder();
        try
        {
            var now = new DateTime(2026, 12, 27, 4, 0, 0);
            var oldMedia = BackupRules.MediaFolderName(BackupRules.FileName(now.AddDays(-31)));
            var newMedia = BackupRules.MediaFolderName(BackupRules.FileName(now.AddDays(-1)));
            string[] others = ["warnet-backup-catatan.media", "foto-saya", "warnet-backup-20250101-0400.media.lama"];
            foreach (var d in others.Append(oldMedia).Append(newMedia)) Picture(folder, Path.Combine(d, "x.png"));
            BackupService.Prune(folder, now);
            Assert.False(Directory.Exists(Path.Combine(folder, oldMedia)));
            Assert.True(Directory.Exists(Path.Combine(folder, newMedia)));
            foreach (var d in others) Assert.True(Directory.Exists(Path.Combine(folder, d)));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task Banner_without_its_picture_file_shows_text_only()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Settings.SetBannerAsync(op, "Promo", true, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0], false);
        var file = (await t.Settings.BannerAsync()).ImageFile!;
        File.Delete(Path.Combine(t.Settings.BannerFolder, file));
        var banner = await t.Settings.BannerAsync();
        Assert.Null(banner.ImageFile);
        Assert.Equal("Promo", banner.Text);
    }

    // ================= banner =================
    [Fact]
    public async Task Banner_picture_is_checked_by_its_content()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        byte[] fakePng = [.. "<html>hello</html>"u8];
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Settings.SetBannerAsync(op, "Promo", true, fakePng, false));
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0];
        await t.Settings.SetBannerAsync(op, "Promo malam", true, png, false);
        var banner = await t.Settings.BannerAsync();
        Assert.True(banner.On);
        Assert.EndsWith(".png", banner.ImageFile);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Settings.SetBannerAsync(op, "x", true, new byte[BannerRules.MaxBytes + 1], false));
    }
}
