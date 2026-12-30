using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server.Tests;

// Alur 12 Data Awal. TestDb clock: 21 Dec 2026 10:00 WIB.
public class StartingDataTests
{
    private const int Regular = 1;

    private static PindahanForm Form(string name = "Nanda Pratama", string? username = null, int package = 100, int hours = 63, int minutes = 30,
        DateOnly? bought = null, int classId = Regular) =>
        new(name, username, "081234567890", classId, package, hours, minutes, bought ?? new DateOnly(2026, 12, 5));

    private static async Task<(TestDb T, OperatorSession Op)> OpenAsync(DateOnly? goLive = null)
    {
        var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        await t.Members.SetFeatureAsync(op, true);
        if (goLive is { } g)
        {
            using var db = t.Db();
            db.Settings.Add(new Setting(Setting.GoLiveDate, g.ToString("yyyy-MM-dd")));
            db.SaveChanges();
        }
        t.Gate.Open(StartingDataService.Area);
        return (t, op);
    }

    // ================= one package (form) =================

    [Fact]
    public async Task A_new_customer_gets_an_account_a_slip_and_no_income()
    {
        var (t, op) = await OpenAsync();
        using var _ = t;
        var slip = await t.StartingData.AddAsync(op, Form(), null);
        Assert.Equal("nandapratama", slip.Username);
        Assert.Matches(@"^\d{6}$", slip.TempPassword);
        Assert.Equal(63 * 60 + 30, slip.Minutes);

        using var db = t.Db();
        var member = await db.Members.SingleAsync(m => m.Username == "nandapratama");
        Assert.True(member.MustChangePassword);
        Assert.Null(member.FirstLoginAtUtc);
        Assert.Equal("Nanda Pratama", member.FullName);
        Assert.NotEqual(slip.TempPassword, member.PasswordHash);
        var batch = await db.HourBatches.SingleAsync(b => b.MemberId == member.Id);
        Assert.Equal(BatchSource.Pindahan, batch.Source);
        Assert.Null(batch.PaymentId);
        Assert.False(await db.LedgerEntries.AnyAsync());   // not income
        Assert.False(await db.Payments.AnyAsync());
        Assert.DoesNotContain(db.AuditLogs, a => a.Detail != null && a.Detail.Contains(slip.TempPassword!));
        Assert.Equal(0, (await t.Reports.DailyAsync(new DateOnly(2026, 12, 21))).Total);
        Assert.Contains(await t.Members.ListAsync("pratama"), m => m.Username == "nandapratama");   // found by name
        Assert.True((await t.Members.BatchesAsync(member.Id)).Single().Pindahan);
    }

    [Fact]
    public async Task Expired_future_and_after_go_live_are_refused()
    {
        var (t, op) = await OpenAsync(goLive: new DateOnly(2026, 12, 18));
        using var _ = t;
        // 5 h bought 18 Dec -> ends 19 Dec 23:59, it is 21 Dec now.
        var expired = await t.StartingData.CheckAsync(Form(package: 5, hours: 2, minutes: 0, bought: new DateOnly(2026, 12, 18)));
        Assert.Contains(expired.Errors, e => e.Contains("habis"));
        Assert.Contains((await t.StartingData.CheckAsync(Form(bought: new DateOnly(2026, 12, 19)))).Errors, e => e.Contains("mulai pakai"));
        Assert.Contains((await t.StartingData.CheckAsync(Form(bought: new DateOnly(2026, 12, 25)))).Errors, e => e.Contains("masa depan"));
        Assert.Contains((await t.StartingData.CheckAsync(Form(hours: 101, minutes: 0))).Errors, e => e.Contains("lebih dari paket"));
        Assert.Contains((await t.StartingData.CheckAsync(Form(package: 7))).Errors, e => e.Contains("5, 10, atau 100"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.StartingData.AddAsync(op, Form(bought: new DateOnly(2026, 12, 25)), null));
    }

    [Fact]
    public async Task Expiry_edges_for_5_10_100_hours()
    {
        var (t, op) = await OpenAsync();
        using var _ = t;
        // Bought 20 Dec: 5 h ends 21 Dec 23:59 WIB (today, still valid).
        var five = await t.StartingData.CheckAsync(Form(package: 5, hours: 1, minutes: 0, bought: new DateOnly(2026, 12, 20)));
        Assert.True(five.Ok);
        Assert.Equal(StartingDataRules.EndOfDayUtc(new DateOnly(2026, 12, 21)), five.ExpiresAtUtc);
        // Bought 19 Dec: 5 h ended 20 Dec 23:59.
        Assert.False((await t.StartingData.CheckAsync(Form(package: 5, hours: 1, minutes: 0, bought: new DateOnly(2026, 12, 19)))).Ok);
        Assert.True((await t.StartingData.CheckAsync(Form(package: 10, hours: 1, minutes: 0, bought: new DateOnly(2026, 12, 19)))).Ok);
        Assert.True((await t.StartingData.CheckAsync(Form(package: 100, hours: 1, minutes: 0, bought: new DateOnly(2026, 11, 21)))).Ok);
        Assert.False((await t.StartingData.CheckAsync(Form(package: 100, hours: 1, minutes: 0, bought: new DateOnly(2026, 11, 20)))).Ok);
        // One second before midnight vs after.
        t.Time.SetUtcNow(StartingDataRules.EndOfDayUtc(new DateOnly(2026, 12, 21)).AddSeconds(-1));
        Assert.True((await t.StartingData.CheckAsync(Form(package: 5, hours: 1, minutes: 0, bought: new DateOnly(2026, 12, 20)))).Ok);
        t.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.False((await t.StartingData.CheckAsync(Form(package: 5, hours: 1, minutes: 0, bought: new DateOnly(2026, 12, 20)))).Ok);
    }

    [Fact]
    public async Task Typed_expiry_needs_a_proof_note()
    {
        var (t, op) = await OpenAsync();
        using var _ = t;
        var f = Form(package: 5, hours: 2, minutes: 0, bought: new DateOnly(2026, 12, 1)) with { TypedExpiry = new DateOnly(2026, 12, 24), ExpiryProof = "" };
        Assert.False((await t.StartingData.CheckAsync(f)).Ok);
        var ok = await t.StartingData.CheckAsync(f with { ExpiryProof = "nota tulisan tangan" });
        Assert.True(ok.Ok);
        Assert.Equal(StartingDataRules.EndOfDayUtc(new DateOnly(2026, 12, 24)), ok.ExpiresAtUtc);
    }

    [Fact]
    public async Task Owner_mode_is_checked_on_every_save_and_extended_after()
    {
        var (t, op) = await OpenAsync();
        using var _ = t;
        t.Time.Advance(TimeSpan.FromMinutes(6));
        await Assert.ThrowsAsync<OwnerModeEndedException>(() => t.StartingData.AddAsync(op, Form(), null));
        t.Gate.Open(StartingDataService.Area);
        t.Time.Advance(TimeSpan.FromMinutes(4));
        await t.StartingData.AddAsync(op, Form(), null);
        Assert.True(t.Gate.Remaining > TimeSpan.FromMinutes(4.9));   // 5 minutes again after the save
    }

    [Fact]
    public async Task Same_username_asks_orangnya_sama_then_adds_or_makes_a_new_one()
    {
        var (t, op) = await OpenAsync();
        using var _ = t;
        var first = await t.StartingData.AddAsync(op, Form(name: "Nanda", username: "nanda", package: 10, hours: 5, minutes: 0, bought: new DateOnly(2026, 12, 20)), null);
        var check = await t.StartingData.CheckAsync(Form(name: "Nanda P", username: "nanda"));
        Assert.NotNull(check.Match);
        Assert.True(check.Match!.SameUsername);
        Assert.Equal(300, check.Match.Balance.Single().Minutes);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.StartingData.AddAsync(op, Form(name: "Nanda P", username: "nanda"), null));

        var same = await t.StartingData.AddAsync(op, Form(name: "Nanda P", username: "nanda"), sameMember: true);
        Assert.Equal("nanda", same.Username);
        Assert.Null(same.TempPassword);   // "Password: pakai yang lama"
        var other = await t.StartingData.AddAsync(op, Form(name: "Nanda Lain", username: "nanda"), sameMember: false);
        Assert.Equal("nanda2", other.Username);
        using var db = t.Db();
        Assert.Equal(2, await db.HourBatches.CountAsync(b => b.MemberId == db.Members.Single(m => m.Username == "nanda").Id));
    }

    [Fact]
    public async Task Same_customer_name_is_also_asked_and_a_duplicate_is_warned()
    {
        var (t, op) = await OpenAsync();
        using var _ = t;
        await t.StartingData.AddAsync(op, Form(name: "Rizal Hakim"), null);
        var check = await t.StartingData.CheckAsync(Form(name: "rizal  hakim", username: "rizal99"));
        Assert.NotNull(check.Match);
        Assert.False(check.Match!.SameUsername);
        Assert.NotNull(check.DuplicateWarning);   // same name, class, package, purchase date
        Assert.True(check.Ok);                    // a warning, never a block
    }

    [Fact]
    public async Task Hours_go_into_the_running_session_of_that_class()
    {
        var (t, op) = await OpenAsync();
        using var _ = t;
        t.AddMember("sari", "1234", (Regular, 30, TimeSpan.FromDays(5)));
        int pcId;
        using (var db = t.Db()) pcId = (await db.Pcs.FirstAsync(p => p.PcClassId == Regular)).Id;
        Assert.True((await t.Agents.LoginMemberAsync(pcId, "sari", "1234")).Ok);
        Assert.True((await t.Agents.StartMemberSessionAsync(pcId)).Ok);
        await t.Ticker.TickOnceAsync();
        var before = (await t.Dashboard.GetCardsAsync()).Single(c => c.PcId == pcId).SecondsLeft;
        await t.StartingData.AddAsync(op, Form(name: "Sari", username: "sari", package: 10, hours: 2, minutes: 0, bought: new DateOnly(2026, 12, 20)), sameMember: true);
        await t.Ticker.TickOnceAsync();
        var after = (await t.Dashboard.GetCardsAsync()).Single(c => c.PcId == pcId).SecondsLeft;
        Assert.True(after >= before + 2 * 3600 - 5, $"{before} -> {after}");
    }

    [Fact]
    public async Task Two_saves_at_the_same_moment_get_different_usernames()
    {
        var (t, op) = await OpenAsync();
        using var _ = t;
        var a = t.StartingData.AddAsync(op, Form(name: "Budi A", username: "budi"), sameMember: false);
        var b = t.StartingData.AddAsync(op, Form(name: "Budi B", username: "budi"), sameMember: false);
        var both = await Task.WhenAll(a, b);
        Assert.Equal(["budi", "budi2"], both.Select(s => s.Username).Order());
    }

    [Fact]
    public async Task Member_feature_off_refuses()
    {
        var (t, op) = await OpenAsync();
        using var _ = t;
        await t.Members.SetFeatureAsync(op, false);
        Assert.Equal(StartingDataService.MemberOffText, (await Assert.ThrowsAsync<InvalidOperationException>(() => t.StartingData.AddAsync(op, Form(), null))).Message);
    }

    // ================= void =================

    [Fact]
    public async Task Void_frees_an_unused_new_account_and_keeps_the_entry_visible()
    {
        var (t, op) = await OpenAsync();
        using var _ = t;
        await t.StartingData.AddAsync(op, Form(name: "Dobel", username: "dobel"), null);
        var row = (await t.StartingData.ListAsync()).Single();
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.StartingData.VoidAsync(op, row.Id, "Lainnya", ""));   // note required
        var old = await t.StartingData.VoidAsync(op, row.Id, "Dobel", null);
        Assert.Equal(63, old.Hours);   // "Batalkan & ketik ulang"
        var after = (await t.StartingData.ListAsync()).Single();
        Assert.True(after.Voided);
        Assert.Equal("dobel", after.Username);
        Assert.Equal(0, after.MinutesLeftNow);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.StartingData.VoidAsync(op, row.Id, "Dobel", null));
        // The username is free again.
        Assert.Equal("dobel", (await t.StartingData.AddAsync(op, Form(name: "Dobel", username: "dobel", bought: new DateOnly(2026, 12, 6)), null)).Username);
        Assert.DoesNotContain(await t.Members.ListAsync("dobel#"), m => true);
    }

    [Fact]
    public async Task Void_is_refused_while_playing_and_shows_minutes_already_played()
    {
        var (t, op) = await OpenAsync();
        using var _ = t;
        var slip = await t.StartingData.AddAsync(op, Form(name: "Main", username: "main", package: 10, hours: 3, minutes: 0, bought: new DateOnly(2026, 12, 20)), null);
        int pcId;
        using (var db = t.Db()) pcId = (await db.Pcs.FirstAsync(p => p.PcClassId == Regular)).Id;
        Assert.True((await t.Agents.LoginMemberAsync(pcId, "main", slip.TempPassword!)).Ok);
        Assert.True((await t.Agents.ChangeMemberPasswordAsync(pcId, new Warnet.Contracts.ChangePasswordRequest("rahasia", "rahasia"))).Ok);
        Assert.True((await t.Agents.StartMemberSessionAsync(pcId)).Ok);
        for (var i = 0; i < 120; i++) { t.Time.Advance(TimeSpan.FromSeconds(1)); await t.Ticker.TickOnceAsync(); }
        var id = (await t.StartingData.ListAsync()).Single().Id;
        Assert.Contains("sedang main", (await Assert.ThrowsAsync<InvalidOperationException>(() => t.StartingData.VoidAsync(op, id, "Salah jam", null))).Message);
        await t.Agents.LogoutAsync(pcId);
        Assert.InRange(await t.StartingData.PlayedMinutesAsync(id), 1, 3);
        await t.StartingData.VoidAsync(op, id, "Salah jam", "harusnya 2 jam");
        using var db2 = t.Db();
        Assert.Equal("main", (await db2.Members.SingleAsync(m => m.FullName == "Main")).Username);   // used account: not freed
        Assert.NotNull((await db2.Members.SingleAsync(m => m.FullName == "Main")).FirstLoginAtUtc);
    }

    // ================= Excel =================

    private static MemoryStream Workbook(Action<IXLWorksheet> fill)
    {
        using var wb = new XLWorkbook(new MemoryStream(StartingDataService.TemplateBytes()));
        var ws = wb.Worksheet("Pindahan");
        ws.Row(2).Clear();
        fill(ws);
        var ms = new MemoryStream();
        wb.SaveAs(ms);
        ms.Position = 0;
        return ms;
    }

    private static void Put(IXLWorksheet ws, int row, params object?[] values)
    {
        for (var i = 0; i < values.Length; i++)
            if (values[i] is not null) ws.Cell(row, i + 1).Value = XLCellValue.FromObject(values[i]);
    }

    [Fact]
    public void Template_is_a_real_xlsx_with_text_columns()
    {
        using var wb = new XLWorkbook(new MemoryStream(StartingDataService.TemplateBytes()));
        var ws = wb.Worksheet("Pindahan");
        Assert.Equal(StartingDataRules.Columns, Enumerable.Range(1, 7).Select(c => ws.Cell(1, c).GetString()));
        Assert.Equal("63:30", ws.Cell(2, 6).GetString());
        Assert.Equal("081234567890", ws.Cell(2, 3).GetString());
        Assert.Equal("@", ws.Cell(50, 6).Style.NumberFormat.Format);
        Assert.NotNull(wb.Worksheet("Petunjuk"));
    }

    [Fact]
    public async Task Excel_preview_marks_every_row_and_saves_only_the_ok_ones_once()
    {
        var (t, op) = await OpenAsync(goLive: new DateOnly(2026, 12, 18));
        using var _ = t;
        await t.StartingData.AddAsync(op, Form(name: "Ada", username: "ada"), null);
        using var file = Workbook(ws =>
        {
            Put(ws, 2, "Tono", "", "081211112222", "Regular", 100, "63:30", "05/12/2026");      // OK, auto username
            Put(ws, 3, "Wati", "wati", "", "vip", 100, "8:00", "17/12/2026");                     // OK
            Put(ws, 4, "Salah Kelas", "", "", "Gold", 10, "8:00", "17/12/2026");
            Put(ws, 5, "Terlalu", "", "", "Regular", 5, "6:00", "17/12/2026");                     // more than package
            Put(ws, 6, "Titik", "", "", "Regular", 100, "63.30", "05/12/2026");                    // 63.30 as text
            Put(ws, 7, "Habis", "", "", "Regular", 5, "2:00", "01/12/2026");                       // expired
            Put(ws, 8, "Nanti", "", "", "Regular", 100, "10:00", "19/12/2026");                    // after go-live
            Put(ws, 9, "Pakai", "ada", "", "Regular", 100, "10:00", "05/12/2026");                 // username used
            Put(ws, 10, "Dua", "kembar", "", "Regular", 100, "10:00", "05/12/2026");
            Put(ws, 11, "Dua Lagi", "kembar", "", "Regular", 100, "10:00", "05/12/2026");          // duplicate in file
            Put(ws, 12, "Telp", "", "12ab", "Regular", 100, "10:00", "05/12/2026");                // bad phone
            Put(ws, 14, "Jam Asli", "", "", "Premium", 100, null, null);                           // row 13 empty: skipped
            // Typed into cells that are not Text (the person changed the format): a real duration and a real date.
            ws.Cell(14, 6).Style.NumberFormat.Format = "[h]:mm";
            ws.Cell(14, 6).Value = 63.5 / 24;
            ws.Cell(14, 7).Style.NumberFormat.Format = "dd/mm/yyyy";
            ws.Cell(14, 7).Value = new DateTime(2026, 12, 5);
        });
        var preview = await t.StartingData.PreviewAsync(file, "pelanggan.xlsx");
        Assert.Equal(12, preview.Rows.Count);
        string? Err(int row) => preview.Rows.Single(r => r.Row == row).Error;
        Assert.Null(Err(2));
        Assert.Equal("tono", preview.Rows.Single(r => r.Row == 2).Username);
        Assert.Null(Err(3));
        Assert.Contains("tidak dikenal", Err(4));
        Assert.Contains("lebih dari paket", Err(5));
        Assert.Contains("Sisa jam salah", Err(6));
        Assert.Contains("habis", Err(7));
        Assert.Contains("mulai pakai", Err(8));
        Assert.Contains("sudah dipakai", Err(9));
        Assert.Contains("dobel", Err(10));
        Assert.Contains("dobel", Err(11));
        Assert.NotNull(Err(12));
        Assert.Null(Err(14));
        Assert.Equal(63 * 60 + 30, preview.Rows.Single(r => r.Row == 14).Form.Hours * 60 + preview.Rows.Single(r => r.Row == 14).Form.Minutes);

        var result = await t.StartingData.SaveImportAsync(op, preview);
        Assert.Equal(3, result.Slips.Count);
        Assert.Equal(9, result.NotSaved);
        Assert.All(result.Slips, s => Assert.Matches(@"^\d{6}$", s.TempPassword));
        using (var db = t.Db())
        {
            Assert.Equal(1, await db.ImportBatches.CountAsync());
            Assert.False(await db.LedgerEntries.AnyAsync());
        }

        // The same file again: "Sudah pernah dimasukkan".
        file.Position = 0;
        var again = await t.StartingData.PreviewAsync(file, "pelanggan.xlsx");
        Assert.Contains("Sudah pernah dimasukkan", again.Rows.Single(r => r.Row == 2).Error);
    }

    [Fact]
    public async Task Excel_wrong_files_have_clear_messages()
    {
        var (t, _) = await OpenAsync();
        using var __ = t;
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.StartingData.PreviewAsync(new MemoryStream([1, 2, 3]), "data.csv"));
        Assert.Contains("bukan Excel", (await Assert.ThrowsAsync<InvalidOperationException>(() => t.StartingData.PreviewAsync(new MemoryStream([1, 2, 3]), "data.xlsx"))).Message);
        using var noCols = Workbook(ws => { ws.Cell(1, 6).Value = "jam"; Put(ws, 2, "A", "", "", "Regular", 10, "1:00", "17/12/2026"); });
        Assert.Contains("sisa_jam", (await Assert.ThrowsAsync<InvalidOperationException>(() => t.StartingData.PreviewAsync(noCols, "x.xlsx"))).Message);
        using var big = Workbook(ws => { for (var r = 2; r <= 1002; r++) Put(ws, r, $"Orang {r}", "", "", "Regular", 10, "1:00", "17/12/2026"); });
        Assert.Contains("1000", (await Assert.ThrowsAsync<InvalidOperationException>(() => t.StartingData.PreviewAsync(big, "x.xlsx"))).Message);
    }

    // ================= old income + reports =================

    [Fact]
    public async Task Old_income_is_saved_per_month_with_history_and_never_in_daily_reports()
    {
        var (t, op) = await OpenAsync(goLive: new DateOnly(2026, 12, 18));
        using var _ = t;
        var months = await t.StartingData.IncomeMonthsAsync();
        Assert.Equal((2026, 12), (months[0].Year, months[0].Month));
        Assert.Equal("(tgl 1–17)", months[0].GoLiveNote);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.StartingData.SaveIncomeAsync(op, 2026, 11, 500, null, null, null));   // Rp1–999
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.StartingData.SaveIncomeAsync(op, 2027, 1, 15_000_000, null, null, null));

        await t.StartingData.SaveIncomeAsync(op, 2026, 11, 15_000_000, 4_000_000, null, "dari buku kas");
        var changed = await t.StartingData.SaveIncomeAsync(op, 2026, 11, 16_000_000, 4_000_000, null, "dari buku kas");
        Assert.Contains("Rp15.000.000 → Rp16.000.000", changed);
        await t.StartingData.SaveIncomeAsync(op, 2026, 12, 6_000_000, null, 250_000, null);   // go-live month, days 1–17
        var history = await t.StartingData.IncomeHistoryAsync();
        Assert.Equal(3, history.Count);

        var report = await t.Reports.MonthsAsync(2026);
        var nov = report.Single(m => m.Month == 11);
        Assert.True(nov.OldData);
        Assert.Equal(20_000_000, nov.Total);
        var dec = report.Single(m => m.Month == 12);
        Assert.True(dec.Partial);
        Assert.Equal(250_000, dec.Other);
        Assert.Equal(6_250_000, dec.OldPart);
        Assert.Equal(0, (await t.Reports.DailyAsync(new DateOnly(2026, 11, 15))).Total);   // never in daily reports

        await t.StartingData.SaveIncomeAsync(op, 2026, 11, null, null, null, null);       // all empty = deleted
        Assert.DoesNotContain(await t.Reports.MonthsAsync(2026), m => m.Month == 11);
    }

    [Fact]
    public async Task Carried_over_hours_show_in_the_hours_report_not_as_sold()
    {
        var (t, op) = await OpenAsync();
        using var _ = t;
        await t.StartingData.AddAsync(op, Form(hours: 10, minutes: 0), null);
        var hours = await t.Reports.HoursAsync(2026, 12);
        Assert.Equal(600, hours.CarriedOverMinutes);
        Assert.Equal(0, hours.SoldMinutes);
        var shift = await t.Tx.NumbersAsync(op.Shift!.Id);
        Assert.Equal(0, shift.Total);
    }

    // ================= migration on an existing database =================

    [Fact]
    public async Task Migration_keeps_existing_members_as_already_logged_in()
    {
        var path = Path.Combine(Path.GetTempPath(), $"warnet-mig-{Guid.NewGuid():N}.db");
        try
        {
            var sp = new ServiceCollection().AddDbContextFactory<WarnetDbContext>(o => o.UseSqlite($"Data Source={path};Pooling=False")).BuildServiceProvider();
            var f = sp.GetRequiredService<IDbContextFactory<WarnetDbContext>>();
            using (var db = f.CreateDbContext()) db.GetService<IMigrator>().Migrate("20261227160844_Alur11Setup");
            using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                c.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "INSERT INTO Members (Username, PasswordHash, MustChangePassword, CreatedAtUtc, Status) VALUES ('lama', 'x', 1, '2026-10-01 00:00:00', 0)";
                cmd.ExecuteNonQuery();
            }
            using (var db = f.CreateDbContext()) await db.Database.MigrateAsync();
            using (var db = f.CreateDbContext())
            {
                var m = await db.Members.SingleAsync(x => x.Username == "lama");
                Assert.NotNull(m.FirstLoginAtUtc);   // a reset there is not "ini pertama kali kamu masuk"
                Assert.False(await db.PindahanEntries.AnyAsync());
            }
            sp.Dispose();
        }
        finally { SqliteConnection.ClearAllPools(); File.Delete(path); }
    }
}
