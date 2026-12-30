using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// Form / Excel row of a carried-over package. TypedExpiry: the customer has proof of another end date.
public sealed record PindahanForm(
    string? Name, string? Username, string? Phone, int ClassId, int PackageHours, int Hours, int Minutes,
    DateOnly? PurchaseDate, DateOnly? TypedExpiry = null, string? ExpiryProof = null);

public sealed record ClassBalance(string ClassName, long Minutes);

// "Orangnya sama?": an existing member with this username or this customer name.
public sealed record MemberMatch(int MemberId, string Username, string? FullName, bool SameUsername, IReadOnlyList<ClassBalance> Balance);

public sealed record PindahanCheck(IReadOnlyList<string> Errors, DateTime? ExpiresAtUtc, string Username, MemberMatch? Match, string? DuplicateWarning)
{
    public bool Ok => Errors.Count == 0;
}

// What the slip shows. TempPassword null = existing account ("Password: pakai yang lama").
public sealed record PindahanSlip(string CustomerName, string Username, string? TempPassword, string ClassName, int PackageHours,
    int Minutes, DateTime ExpiresAtUtc);

public sealed record PindahanRow(int Id, string CustomerName, string Username, string ClassName, int PackageHours, int MinutesRemaining,
    long MinutesLeftNow, DateTime ExpiresAtUtc, string OperatorName, DateTime CreatedAtUtc, bool FromExcel,
    bool Voided, string? VoidReason, DateTime? VoidedAtUtc, int MinutesPlayedAtVoid);

// One Excel row in the preview. Row = the Excel row number. Error null = OK.
public sealed record ExcelRow(int Row, PindahanForm Form, string Username, string? Error, string? Note, DateTime? ExpiresAtUtc, string ClassName)
{
    public bool Ok => Error is null;
}

public sealed record ExcelPreview(string FileName, IReadOnlyList<ExcelRow> Rows)
{
    public int OkCount => Rows.Count(r => r.Ok);
}

public sealed record ImportResult(IReadOnlyList<PindahanSlip> Slips, int NotSaved);

public sealed record IncomeMonth(int Year, int Month, string? GoLiveNote, long? Billing, long? Fnb, long? Other, string? Note)
{
    public string Key => StartingDataRules.MonthKey(Year, Month);
    public long Total => (Billing ?? 0) + (Fnb ?? 0) + (Other ?? 0);
}

public sealed record IncomeHistoryRow(DateTime AtUtc, string OperatorName, string Detail);

// The owner PIN is needed again (owner mode ended while typing). The typed data stays on the screen.
public sealed class OwnerModeEndedException()
    : InvalidOperationException("Mode owner sudah habis. Masukkan PIN owner lagi; data yang diketik tetap ada.");

// Alur 12 "Data Awal" (PRD 8.12, TRD 9.7): carried-over packages and old monthly income. NEVER in the ledger.
public sealed class StartingDataService(
    IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time, WriteLock writeLock, OwnerGate gate, SettingsService? settings = null)
{
    public const string Area = "data-awal";

    private DateTime Now => time.GetUtcNow().UtcDateTime;
    private DateOnly Today => DateOnly.FromDateTime(Fmt.ToJakarta(Now));

    // FR-D14: the PIN gate of the menu is enough, checked again on every write; every save gives 5 more minutes.
    private void NeedOwner()
    {
        if (!gate.IsOpen(Area)) throw new OwnerModeEndedException();
    }

    private static Operator Who(OperatorSession op) => op.Operator ?? throw new InvalidOperationException("Operator belum login.");

    public static async Task<DateOnly?> GoLiveAsync(WarnetDbContext db) =>
        DateOnly.TryParse(await db.Settings.Where(s => s.Key == Setting.GoLiveDate).Select(s => s.Value).SingleOrDefaultAsync(), out var d) ? d : null;

    private async Task<IReadOnlyDictionary<int, int>> ValidityAsync(WarnetDbContext db) =>
        settings is null ? PriceRules.DefaultValidity : await settings.ValidityAsync(db);

    // ================= checks (form and Excel) =================

    public async Task<PindahanCheck> CheckAsync(PindahanForm f)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await CheckAsync(db, f);
    }

    private async Task<PindahanCheck> CheckAsync(WarnetDbContext db, PindahanForm f)
    {
        var errors = new List<string>();
        var name = (f.Name ?? "").Trim();
        if (StartingDataRules.NameError(name) is { } e1) errors.Add(e1);
        if (!await db.PcClasses.AnyAsync(c => c.Id == f.ClassId)) errors.Add("Pilih kelas.");
        if (StartingDataRules.PackageError(f.PackageHours) is { } e2) errors.Add(e2);
        else if (StartingDataRules.RemainingError(f.PackageHours, f.Hours, f.Minutes) is { } e3) errors.Add(e3);
        if (!string.IsNullOrWhiteSpace(f.Phone) && QueueRules.PhoneError(f.Phone) is { } e4) errors.Add(e4);

        var username = MemberRules.Normalize(f.Username);
        if (username.Length > 0 && MemberRules.UsernameError(username) is { } e5) errors.Add(e5);

        DateTime? expires = null;
        if (f.PurchaseDate is not { } bought) errors.Add("Isi tanggal beli.");
        else if (StartingDataRules.PurchaseDateError(bought, Today, await GoLiveAsync(db)) is { } e6) errors.Add(e6);
        else if (f.PackageHours is 5 or 10 or 100)
        {
            if (f.TypedExpiry is { } typed)
            {
                if (StartingDataRules.TypedExpiryError(typed, f.ExpiryProof, Now) is { } e7) errors.Add(e7);
                else expires = StartingDataRules.EndOfDayUtc(typed);
            }
            else
            {
                expires = StartingDataRules.ExpiresAtUtc(bought, f.PackageHours, await ValidityAsync(db));
                if (expires <= Now) errors.Add(StartingDataRules.ExpiredText(expires.Value));
            }
        }

        // FR-D18: the same username or the same customer name already exists.
        MemberMatch? match = null;
        if (username.Length == 0 && name.Length >= 2) username = StartingDataRules.AutoUsername(name);
        var byName = StartingDataRules.NameKey(name);
        var members = await db.Members.Where(m => m.Status == MemberStatus.Active).ToListAsync();
        var hit = members.FirstOrDefault(m => m.Username == username)
            ?? (byName.Length > 0 ? members.FirstOrDefault(m => StartingDataRules.NameKey(m.FullName) == byName) : null);
        if (hit is not null)
        {
            var classes = await db.PcClasses.ToDictionaryAsync(c => c.Id, c => c.Name);
            var balance = (await db.HourBatches.Where(b => b.MemberId == hit.Id && b.MinutesBalance > 0 && b.ExpiresAtUtc > Now).ToListAsync())
                .GroupBy(b => b.PcClassId).Select(g => new ClassBalance(classes[g.Key], g.Sum(b => (long)b.MinutesBalance))).ToList();
            match = new MemberMatch(hit.Id, hit.Username, hit.FullName, hit.Username == username, balance);
        }

        // Warn (never block) when the same package was already entered.
        string? duplicate = null;
        if (f.PurchaseDate is { } d && await DuplicateAsync(db, name, f.ClassId, f.PackageHours, d))
            duplicate = "Paket yang sama (nama, kelas, paket, tanggal beli) sudah pernah dimasukkan. Yakin bukan dobel?";
        return new PindahanCheck(errors, expires, username, match, duplicate);
    }

    private static async Task<bool> DuplicateAsync(WarnetDbContext db, string name, int classId, int package, DateOnly bought)
    {
        var key = StartingDataRules.NameKey(name);
        var same = await db.PindahanEntries.Where(e => e.VoidedAtUtc == null && e.PcClassId == classId && e.PackageHours == package && e.PurchaseDate == bought)
            .Select(e => e.CustomerName).ToListAsync();
        return same.Any(n => StartingDataRules.NameKey(n) == key);
    }

    // ================= save one (form) =================

    // sameMember: the answer to "Orangnya sama?" (null when there was no question).
    public async Task<PindahanSlip> AddAsync(OperatorSession op, PindahanForm f, bool? sameMember)
    {
        NeedOwner();
        var who = Who(op);
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        if (!await MemberService.FeatureOnAsync(db)) throw new InvalidOperationException(MemberOffText);
        var check = await CheckAsync(db, f);
        if (!check.Ok) throw new InvalidOperationException(check.Errors[0]);
        if (check.Match is not null && sameMember is null) throw new InvalidOperationException("Jawab dulu: orangnya sama?");
        await using var tx = await db.Database.BeginTransactionAsync();
        var slip = await CreateAsync(db, f, check, sameMember == true ? check.Match : null, null, who.Id);
        db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.Pindahan,
            $"Pindahan: {slip.CustomerName} ({slip.Username}), {slip.ClassName} {slip.PackageHours} Jam, sisa {TransactionService.Hm(slip.Minutes)}"));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        gate.Open(Area);
        return slip;
    }

    public const string MemberOffText = "Fitur member sedang mati. Nyalakan dulu di Pengaturan → Aturan.";

    // Member (new or existing), the batch (no ledger line), the entry. The caller saves and commits.
    private async Task<PindahanSlip> CreateAsync(WarnetDbContext db, PindahanForm f, PindahanCheck check, MemberMatch? addTo, int? importId, int operatorId)
    {
        var now = Now;
        var name = f.Name!.Trim();
        var phone = string.IsNullOrWhiteSpace(f.Phone) ? null : QueueRules.NormalizePhone(f.Phone);
        Member member;
        string? temp = null;
        if (addTo is not null)
        {
            member = await db.Members.SingleAsync(m => m.Id == addTo.MemberId);
            member.SetContact(member.FullName is null ? name : null, member.Phone is null ? phone : null);
        }
        else
        {
            var taken = (await db.Members.Select(m => m.Username).ToListAsync()).ToHashSet();
            var username = StartingDataRules.NextFreeUsername(check.Username, taken);
            temp = StartingDataRules.NewTemporaryPassword();
            member = new Member(username, SaleService.HashMemberPassword(temp), now, mustChangePassword: true);
            member.SetContact(name, phone);
            db.Members.Add(member);
            await db.SaveChangesAsync();
        }
        var minutes = f.Hours * 60 + f.Minutes;
        var purchasedUtc = StartingDataRules.EndOfDayUtc(f.PurchaseDate!.Value).AddSeconds(-1);
        var batch = HourBatch.Pindahan(member.Id, f.ClassId, minutes, purchasedUtc, check.ExpiresAtUtc!.Value);
        db.HourBatches.Add(batch);
        await db.SaveChangesAsync();
        // Playing right now in this class: the hours count at once, like a purchase (also ends grace).
        var running = await db.Sessions.Where(s => s.MemberId == member.Id && s.State != SessionState.Ended)
            .Join(db.Pcs, s => s.PcId, p => p.Id, (s, p) => new { s, p.PcClassId }).SingleOrDefaultAsync();
        if (running is not null && running.PcClassId == f.ClassId)
            running.s.HoursAdded([.. await SaleService.BatchesOfAsync(db, running.s, f.ClassId)], now);
        db.PindahanEntries.Add(new PindahanEntry(member.Id, batch.Id, name, member.Username, phone, f.ClassId, f.PackageHours, minutes,
            f.PurchaseDate.Value, batch.ExpiresAtUtc, f.TypedExpiry is null ? null : f.ExpiryProof!.Trim(), addTo is null, importId, operatorId, now));
        var cls = await db.PcClasses.Where(c => c.Id == f.ClassId).Select(c => c.Name).SingleAsync();
        return new PindahanSlip(name, member.Username, temp, cls, f.PackageHours, minutes, batch.ExpiresAtUtc);
    }

    // ================= list + void =================

    public async Task<IReadOnlyList<PindahanRow>> ListAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var classes = await db.PcClasses.ToDictionaryAsync(c => c.Id, c => c.Name);
        var ops = await db.Operators.ToDictionaryAsync(o => o.Id, o => o.DisplayName);
        var entries = await db.PindahanEntries.OrderByDescending(e => e.Id).ToListAsync();
        var batchIds = entries.Select(e => e.HourBatchId).ToList();
        var batches = await db.HourBatches.Where(b => batchIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id);
        return entries.Select(e => new PindahanRow(e.Id, e.CustomerName, e.Username, classes[e.PcClassId], e.PackageHours, e.MinutesRemaining,
            batches.TryGetValue(e.HourBatchId, out var b) && b.IsUsable(Now) ? b.MinutesBalance : 0, e.ExpiresAtUtc,
            ops.GetValueOrDefault(e.OperatorId, "?"), e.CreatedAtUtc, e.ImportBatchId is not null,
            e.IsVoided, e.VoidReason, e.VoidedAtUtc, e.MinutesPlayedAtVoid)).ToList();
    }

    // How much of this entry was already played (shown before voiding).
    public async Task<int> PlayedMinutesAsync(int entryId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var e = await db.PindahanEntries.SingleAsync(x => x.Id == entryId);
        return Played(await db.HourBatches.SingleAsync(b => b.Id == e.HourBatchId));
    }

    private static int Played(HourBatch b) => b.MinutesInitial - b.MinutesBalance - b.MinutesExpired - b.MinutesVoided;

    // FR-D21. Returns the old values (for "Batalkan & ketik ulang").
    public async Task<PindahanForm> VoidAsync(OperatorSession op, int entryId, string reason, string? note)
    {
        NeedOwner();
        var who = Who(op);
        if (!StartingDataRules.VoidReasons.Contains(reason)) throw new InvalidOperationException("Pilih alasan.");
        if (reason == "Lainnya" && (note ?? "").Trim().Length < 3) throw new InvalidOperationException("Tulis alasannya (minimal 3 huruf).");
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        var e = await db.PindahanEntries.SingleAsync(x => x.Id == entryId);
        if (e.IsVoided) throw new InvalidOperationException("Sudah dibatalkan.");
        if (await db.Sessions.AnyAsync(s => s.MemberId == e.MemberId && s.State != SessionState.Ended))
            throw new InvalidOperationException($"{e.Username} sedang main. Batalkan setelah dia selesai.");
        var batch = await db.HourBatches.SingleAsync(b => b.Id == e.HourBatchId);
        var played = Played(batch);
        if (batch.MinutesBalance > 0) batch.RemoveMinutes(batch.MinutesBalance);
        var text = reason == "Lainnya" ? note!.Trim() : string.IsNullOrWhiteSpace(note) ? reason : $"{reason}: {note!.Trim()}";
        e.Void(text, played, who.Id, Now);

        // An account made by this entry, never used, nothing else: the username becomes free again.
        var member = await db.Members.SingleAsync(m => m.Id == e.MemberId);
        if (e.NewAccount && member.FirstLoginAtUtc is null
            && !await db.HourBatches.AnyAsync(b => b.MemberId == member.Id && b.Id != batch.Id)
            && !await db.Sessions.AnyAsync(s => s.MemberId == member.Id)
            && !await db.Payments.AnyAsync(p => p.MemberId == member.Id))
            member.FreeUsername(e.Id);

        db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.Pindahan,
            $"Pindahan dibatalkan: {e.CustomerName} ({e.Username}), {e.PackageHours} Jam, alasan: {text}, sudah dipakai {TransactionService.Hm(played)}"));
        await db.SaveChangesAsync();
        gate.Open(Area);
        var h = e.MinutesRemaining / 60;
        return new PindahanForm(e.CustomerName, e.Username, e.Phone, e.PcClassId, e.PackageHours,
            h, e.MinutesRemaining % 60, e.PurchaseDate, e.ExpiryProof is null ? null : DateOnly.FromDateTime(Fmt.ToJakarta(e.ExpiresAtUtc)), e.ExpiryProof);
    }

    // ================= Excel (FR-D6, FR-D20) =================

    public static byte[] TemplateBytes()
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Pindahan");
        for (var i = 0; i < StartingDataRules.Columns.Length; i++)
        {
            var cell = ws.Cell(1, i + 1);
            cell.Value = StartingDataRules.Columns[i];
            cell.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#DBEAFE"));
        }
        // sisa_jam, no_hp, tanggal_beli as TEXT: Excel must not turn 63:30 into a time or drop the leading 0.
        foreach (var col in new[] { 3, 6, 7 }) ws.Range(2, col, StartingDataRules.MaxRows + 1, col).Style.NumberFormat.Format = "@";
        object[] example = ["Nanda Pratama", "nanda", "081234567890", "Regular", 100, "63:30", "05/12/2026"];
        for (var i = 0; i < example.Length; i++)
            ws.Cell(2, i + 1).Value = example[i] is int n ? n : XLCellValue.FromObject(example[i]);
        ws.Row(2).Style.Font.SetItalic().Font.SetFontColor(XLColor.Gray);
        ws.Columns().AdjustToContents();
        ws.SheetView.FreezeRows(1);

        var help = wb.AddWorksheet("Petunjuk");
        string[] lines =
        [
            "CARA MENGISI (satu baris = satu paket pelanggan)",
            "nama: nama pelanggan (wajib).",
            "username: boleh kosong, dibuat otomatis dari nama.",
            "no_hp: boleh kosong. Contoh 081234567890.",
            "kelas: Regular, Premium, atau VIP.",
            "paket: 5, 10, atau 100.",
            "sisa_jam: jam:menit, contoh 63:30 (63 jam 30 menit). Jangan pakai titik.",
            "tanggal_beli: tanggal paket dibeli, dd/mm/yyyy, contoh 05/12/2026.",
            "Baris contoh (abu-abu) boleh dihapus atau ditimpa.",
            "Masa berlaku dihitung dari tanggal beli. Yang sudah habis tidak bisa dipindahkan.",
        ];
        for (var i = 0; i < lines.Length; i++) help.Cell(i + 1, 1).Value = lines[i];
        help.Cell(1, 1).Style.Font.SetBold();
        help.Column(1).Width = 90;

        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<ExcelPreview> PreviewAsync(Stream file, string fileName)
    {
        if (!fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Pilih file Excel .xlsx (pakai template).");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        if (ms.Length > StartingDataRules.MaxFileBytes) throw new InvalidOperationException("File lebih dari 5 MB.");
        ms.Position = 0;
        XLWorkbook wb;
        try { wb = new XLWorkbook(ms); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { throw new InvalidOperationException("File ini bukan Excel .xlsx yang bisa dibaca. Simpan ulang sebagai .xlsx."); }
        using (wb)
        {
            var ws = wb.Worksheets.FirstOrDefault(w => w.Name.Equals("Pindahan", StringComparison.OrdinalIgnoreCase)) ?? wb.Worksheet(1);
            var header = new Dictionary<string, int>();
            foreach (var c in ws.Row(1).CellsUsed()) header[c.GetString().Trim().ToLowerInvariant()] = c.Address.ColumnNumber;
            var missing = StartingDataRules.Columns.Where(c => !header.ContainsKey(c)).ToList();
            if (missing.Count > 0) throw new InvalidOperationException($"Kolom tidak ada: {string.Join(", ", missing)}. Pakai template.");

            var last = ws.LastRowUsed()?.RowNumber() ?? 1;
            var raw = new List<(int Row, Dictionary<string, IXLCell> Cells)>();
            for (var r = 2; r <= last; r++)
            {
                var cells = StartingDataRules.Columns.ToDictionary(c => c, c => ws.Cell(r, header[c]));
                if (cells.Values.All(c => c.IsEmpty() || c.GetString().Trim().Length == 0)) continue;   // empty row
                raw.Add((r, cells));
            }
            if (raw.Count > StartingDataRules.MaxRows) throw new InvalidOperationException($"Paling banyak {StartingDataRules.MaxRows} baris dalam satu file.");

            await using var db = await dbFactory.CreateDbContextAsync();
            var rows = await CheckRowsAsync(db, raw.Select(x => (x.Row, ReadRow(x.Cells, out var parseError, out var cls), parseError, cls)).ToList());
            return new ExcelPreview(fileName, rows);
        }
    }

    // One Excel row into a form. Cells are read as text only (never formulas or links).
    private static PindahanForm ReadRow(Dictionary<string, IXLCell> c, out string? error, out string className)
    {
        error = null;
        string Text(string col) => c[col].IsEmpty() ? "" : c[col].GetFormattedString().Trim();
        className = Text("kelas");

        var package = 0;
        var pkText = Text("paket").Replace("jam", "", StringComparison.OrdinalIgnoreCase).Trim();
        if (!int.TryParse(pkText, out package)) error ??= "Paket harus 5, 10, atau 100.";

        (int Hours, int Minutes)? remaining = null;
        var sisa = c["sisa_jam"];
        // A real Excel time / duration (63:30 typed in a normal cell = 2.6458 days), or a plain number of hours (63).
        if (sisa.DataType is XLDataType.TimeSpan or XLDataType.DateTime
            || (sisa.DataType is XLDataType.Number && sisa.Style.NumberFormat.Format.Contains(':')))
            remaining = StartingDataRules.FromExcelDays(sisa.Value.GetUnifiedNumber());
        else if (sisa.DataType is XLDataType.Number && sisa.GetDouble() is var n && n == Math.Floor(n) && n is >= 0 and <= 999)
            remaining = ((int)n, 0);
        else remaining = StartingDataRules.ParseRemaining(Text("sisa_jam"));
        if (remaining is null) error ??= "Sisa jam salah. Tulis jam:menit, contoh 63:30.";

        DateOnly? date = null;
        var tgl = c["tanggal_beli"];
        if (tgl.DataType is XLDataType.DateTime) date = DateOnly.FromDateTime(tgl.GetDateTime());
        else date = StartingDataRules.ParseDate(Text("tanggal_beli"));
        if (date is null) error ??= "Tanggal beli salah. Tulis dd/mm/yyyy, contoh 05/12/2026.";

        return new PindahanForm(Text("nama"), Text("username"), Text("no_hp"), 0, package, remaining?.Hours ?? 0, remaining?.Minutes ?? 0, date);
    }

    private async Task<List<ExcelRow>> CheckRowsAsync(WarnetDbContext db, List<(int Row, PindahanForm Form, string? ParseError, string ClassName)> input)
    {
        var classes = await db.PcClasses.ToListAsync();
        var members = await db.Members.ToListAsync();
        var taken = members.Select(m => m.Username).ToHashSet();
        var names = members.Where(m => m.Status == MemberStatus.Active && m.FullName is not null).Select(m => StartingDataRules.NameKey(m.FullName)).ToHashSet();
        var inFile = new HashSet<string>();
        var typedInFile = input.Select(x => MemberRules.Normalize(x.Form.Username)).Where(u => u.Length > 0).GroupBy(u => u).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var result = new List<ExcelRow>();
        foreach (var (row, raw, parseError, className) in input)
        {
            var cls = classes.FirstOrDefault(c => c.Name.Equals(className.Trim(), StringComparison.OrdinalIgnoreCase));
            var form = raw with { ClassId = cls?.Id ?? 0 };
            string? error = parseError;
            if (cls is null) error = $"Kelas \"{className}\" tidak dikenal (Regular / Premium / VIP).";
            string? note = null;
            DateTime? expires = null;
            var username = MemberRules.Normalize(form.Username);
            if (error is null)
            {
                var check = await CheckAsync(db, form);
                if (!check.Ok) error = check.Errors[0];
                expires = check.ExpiresAtUtc;
                if (error is null && check.DuplicateWarning is not null) error = "Sudah pernah dimasukkan.";
            }
            if (error is null)
            {
                if (username.Length > 0)
                {
                    if (taken.Contains(username)) error = "Username sudah dipakai member lain. Masukkan lewat form (bisa ditambahkan ke akun itu).";
                    else if (typedInFile.Contains(username)) error = "Username dobel di file ini.";
                }
                else
                {
                    username = StartingDataRules.NextFreeUsername(StartingDataRules.AutoUsername(form.Name!), taken.Concat(inFile).ToHashSet());
                    note = "Username dibuat otomatis.";
                }
                if (error is null && names.Contains(StartingDataRules.NameKey(form.Name)))
                    note = (note is null ? "" : note + " ") + "Ada member dengan nama yang sama; kalau orangnya sama, pakai form.";
            }
            if (error is null) inFile.Add(username);
            result.Add(new ExcelRow(row, form with { Username = username }, username, error, note, expires, cls?.Name ?? className));
        }
        return result;
    }

    // "SIMPAN n YANG OK": checked again, ONE transaction, then the list with temporary passwords.
    public async Task<ImportResult> SaveImportAsync(OperatorSession op, ExcelPreview preview)
    {
        NeedOwner();
        var who = Who(op);
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        if (!await MemberService.FeatureOnAsync(db)) throw new InvalidOperationException(MemberOffText);
        var again = await CheckRowsAsync(db, preview.Rows.Where(r => r.Ok).Select(r => (r.Row, r.Form with { Username = r.Username }, (string?)null, r.ClassName)).ToList());
        var ok = again.Where(r => r.Ok).ToList();
        if (ok.Count == 0) throw new InvalidOperationException("Tidak ada baris yang bisa disimpan.");
        await using var tx = await db.Database.BeginTransactionAsync();
        var batch = new ImportBatch(preview.FileName, who.Id, ok.Count, preview.Rows.Count - ok.Count, Now);
        db.ImportBatches.Add(batch);
        await db.SaveChangesAsync();
        var slips = new List<PindahanSlip>();
        foreach (var r in ok)
        {
            var check = new PindahanCheck([], r.ExpiresAtUtc, r.Username, null, null);
            slips.Add(await CreateAsync(db, r.Form, check, null, batch.Id, who.Id));
            await db.SaveChangesAsync();
        }
        db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.Pindahan, $"Pindahan dari Excel {preview.FileName}: {ok.Count} disimpan, {preview.Rows.Count - ok.Count} belum"));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        gate.Open(Area);
        return new ImportResult(slips, preview.Rows.Count - ok.Count);
    }

    // ================= slip (58 / 80 mm) =================

    public static IReadOnlyList<string> SlipLines(PindahanSlip s, int paperMm)
    {
        var w = TicketLayout.CharsPerLine(paperMm);
        string Pair(string a, string b) => a + new string(' ', Math.Max(1, w - a.Length - b.Length)) + b;
        string Center(string t) => t.Length >= w ? t[..w] : new string(' ', (w - t.Length) / 2) + t;
        return
        [
            Center("C3NeT"), Center("AKUN MEMBER (PINDAHAN)"), new string('-', w),
            Pair("Nama", s.CustomerName.Length > w - 6 ? s.CustomerName[..(w - 6)] : s.CustomerName),
            Pair("Username", s.Username),
            Pair("Password", s.TempPassword ?? "pakai yang lama"),
            Pair("Kelas", s.ClassName),
            Pair("Paket", $"{s.PackageHours} Jam"),
            Pair("Sisa", TransactionService.Hm(s.Minutes)),
            Pair("Berlaku s/d", Fmt.ToJakarta(s.ExpiresAtUtc).ToString("dd-MM-yyyy HH:mm")),
            new string('-', w),
            Center(s.TempPassword is null ? "Login dengan password lama" : "Login pertama: buat password baru"),
        ];
    }

    // ================= old income (FR-D9..D13, FR-D23) =================

    public async Task<IReadOnlyList<IncomeMonth>> IncomeMonthsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var goLive = await GoLiveAsync(db);
        var rows = await db.HistoricalIncomes.ToListAsync();
        return StartingDataRules.AllowedMonths(Today, goLive).Select(m =>
        {
            var key = StartingDataRules.MonthKey(m.Year, m.Month);
            long? Of(IncomeSource s) => rows.FirstOrDefault(r => r.Month == key && r.Source == s)?.Amount;
            return new IncomeMonth(m.Year, m.Month, StartingDataRules.GoLiveMonthNote(m.Year, m.Month, goLive),
                Of(IncomeSource.Billing), Of(IncomeSource.Fnb), Of(IncomeSource.Other), rows.FirstOrDefault(r => r.Month == key && r.Note is not null)?.Note);
        }).ToList();
    }

    // null / 0 = nothing for that source (deleted). Returns what changed ("" = nothing).
    public async Task<string> SaveIncomeAsync(OperatorSession op, int year, int month, long? billing, long? fnb, long? other, string? note)
    {
        NeedOwner();
        var who = Who(op);
        foreach (var a in new[] { billing, fnb, other })
            if (StartingDataRules.AmountError(a) is { } e) throw new InvalidOperationException(e);
        using var _ = await writeLock.EnterAsync();
        await using var db = await dbFactory.CreateDbContextAsync();
        if (!StartingDataRules.AllowedMonths(Today, await GoLiveAsync(db)).Contains((year, month)))
            throw new InvalidOperationException("Bulan ini tidak bisa diisi (hanya sebelum mulai pakai aplikasi, paling lama 24 bulan).");
        var key = StartingDataRules.MonthKey(year, month);
        var changes = new List<string>();
        foreach (var (source, amount) in new[] { (IncomeSource.Billing, billing), (IncomeSource.Fnb, fnb), (IncomeSource.Other, other) })
        {
            var row = await db.HistoricalIncomes.SingleOrDefaultAsync(r => r.Month == key && r.Source == source);
            var old = row?.Amount ?? 0;
            var value = amount ?? 0;
            if (value == 0 && row is not null) db.HistoricalIncomes.Remove(row);
            else if (value > 0 && row is null) db.HistoricalIncomes.Add(new HistoricalIncome(key, source, value, note, Now));
            else if (row is not null) row.Set(value, note, Now);
            if (old != value) changes.Add($"{SourceText(source)}: {Fmt.Rp(old)} → {Fmt.Rp(value)}");
        }
        var text = string.Join(", ", changes);
        if (text.Length > 0)
            db.AuditLogs.Add(new AuditLog(Now, who.Id, AuditActions.OldIncome, $"{key} {text}"));
        await db.SaveChangesAsync();
        gate.Open(Area);
        return text;
    }

    public static string SourceText(IncomeSource s) => s switch { IncomeSource.Billing => "Billing", IncomeSource.Fnb => "F&B", _ => "Lainnya" };

    public async Task<IReadOnlyList<IncomeHistoryRow>> IncomeHistoryAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var ops = await db.Operators.ToDictionaryAsync(o => o.Id, o => o.DisplayName);
        return (await db.AuditLogs.Where(a => a.Action == AuditActions.OldIncome).OrderByDescending(a => a.Id).Take(200).ToListAsync())
            .Select(a => new IncomeHistoryRow(a.AtUtc, a.OperatorId is { } id ? ops.GetValueOrDefault(id, "?") : "-", a.Detail ?? "")).ToList();
    }
}
