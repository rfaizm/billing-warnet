using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// Kind: "" (not set), "USB" (a Windows printer) or "LAN" (IP + port, usually 9100). Width 58 / 80 mm.
public sealed record PrinterConfig(string Kind, string? UsbName, string? Ip, int Port, int Width)
{
    public static readonly PrinterConfig None = new("", null, null, 9100, 58);
    public bool IsSet => Kind is "USB" or "LAN";
    public string Where => Kind == "LAN" ? $"LAN {Ip}:{Port}" : UsbName ?? "-";
}

// Alur 11 Pengaturan → Printer. No printer set: tickets can still be sold (code + PIN shown on screen).
public sealed class PrinterService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time)
{
    private PrinterConfig? _config;

    public static readonly string[] FailChecklist = ["Printer menyala?", "Kabel terpasang?", "Kertas ada?"];

    public async Task<PrinterConfig> ConfigAsync()
    {
        if (_config is { } c) return c;
        await using var db = await dbFactory.CreateDbContextAsync();
        var raw = await SettingsService.GetAsync(db, Setting.PrinterConfig);
        try { _config = raw is null ? null : JsonSerializer.Deserialize<PrinterConfig>(raw); } catch (JsonException) { _config = null; }
        return _config ??= PrinterConfig.None;
    }

    public static IReadOnlyList<string> UsbPrinters() => RawPrinter.UsbPrinters();

    public static string? Error(PrinterConfig c)
    {
        if (c.Kind == "LAN")
        {
            var parts = (c.Ip ?? "").Split('.');
            if (parts.Length != 4 || !parts.All(p => byte.TryParse(p, out _))) return "Alamat IP salah. Contoh: 192.168.1.50";
            if (c.Port is < 1 or > 65535) return "Port salah. Biasanya 9100.";
        }
        else if (c.Kind == "USB" && string.IsNullOrWhiteSpace(c.UsbName)) return "Pilih printer.";
        else if (!c.IsSet) return "Pilih USB atau LAN.";
        return c.Width is 58 or 80 ? null : "Pilih lebar kertas 58 atau 80 mm.";
    }

    public async Task SaveAsync(OperatorSession op, PrinterConfig config)
    {
        var who = op.Operator ?? throw new InvalidOperationException("Login dulu.");
        if (Error(config) is { } e) throw new InvalidOperationException(e);
        await using var db = await dbFactory.CreateDbContextAsync();
        await SettingsService.SetAsync(db, Setting.PrinterConfig, JsonSerializer.Serialize(config));
        db.AuditLogs.Add(new AuditLog(time.GetUtcNow().UtcDateTime, who.Id, AuditActions.SettingChanged, $"Printer: {config.Where}, {config.Width} mm"));
        await db.SaveChangesAsync();
        _config = config;
    }

    // "Cetak halaman tes" (works before saving). null = sent.
    public static Task<string?> TestAsync(PrinterConfig config)
    {
        if (Error(config) is { } e) return Task.FromResult<string?>(e);
        var w = TicketLayout.CharsPerLine(config.Width);
        var lines = new[]
        {
            "C3NeT WARNET".PadLeft((w + 12) / 2), "HALAMAN TES".PadLeft((w + 11) / 2), new string('-', w),
            config.Where, $"Kertas {config.Width} mm", Fmt.Short(DateTime.UtcNow), new string('-', w),
            string.Concat(Enumerable.Repeat("1234567890", 5))[..w], new string('-', w),
            "Kalau baris angka tidak terpotong,", "ukuran kertas sudah benar."
        };
        return RawPrinter.SendAsync(config.Kind, config.UsbName, config.Ip, config.Port, EscPos(lines));
    }

    // A sold ticket on the saved printer. null = printed (or no printer set: nothing to do).
    public async Task<string?> PrintAsync(IReadOnlyList<string> lines)
    {
        var c = await ConfigAsync();
        return c.IsSet ? await RawPrinter.SendAsync(c.Kind, c.UsbName, c.Ip, c.Port, EscPos(lines)) : null;
    }

    private static byte[] EscPos(IEnumerable<string> lines)
    {
        var bytes = new List<byte> { 0x1B, 0x40 };
        foreach (var line in lines) bytes.AddRange(Encoding.ASCII.GetBytes(line + "\n"));
        bytes.AddRange([0x1B, 0x64, 0x03, 0x1D, 0x56, 0x42, 0x00]);   // feed 3 lines, cut
        return bytes.ToArray();
    }
}
