using System.Text;
using Warnet.Core;

namespace Warnet.Infrastructure;

// Everything printed on a guest ticket.
public sealed record TicketDocument(
    string Code, string Pin, string ClassName, string PackageText, long Price,
    DateTime ValidUntilUtc, string OperatorName, DateTime SoldAtUtc, int? ReplacesPcNumber = null)
{
    // Alur 10 "TIKET PENGGANTI": Rp0, the time of a guest whose PC lost its connection.
    public bool IsReplacement => ReplacesPcNumber is not null;
}

// Prints a ticket. Now: PreviewPrinter (on screen). Later: USB and LAN printers.
public interface ITicketPrinter
{
    Task PrintAsync(TicketDocument doc, int paperMm, CancellationToken ct = default);

    // Any ready-made text lines (e.g. the shift report).
    Task PrintLinesAsync(IReadOnlyList<string> lines, CancellationToken ct = default);
}

// The text lines of a ticket. 58 mm paper = 32 characters per line, 80 mm = 48.
public static class TicketLayout
{
    public static int CharsPerLine(int paperMm) => paperMm >= 80 ? 48 : 32;

    public static IReadOnlyList<string> Lines(TicketDocument d, int paperMm)
    {
        var w = CharsPerLine(paperMm);
        var lines = new List<string>
        {
            Center("C3NeT", w),
            Center("WARNET - E-SPORT - GAMING", w),
            new('-', w),
        };
        if (d.IsReplacement)
        {
            lines.Add(Center("TIKET PENGGANTI", w));
            lines.Add(Center($"dari PC {d.ReplacesPcNumber:00} (koneksi putus)", w));
            lines.Add(new string('-', w));
        }
        lines.AddRange(Pair("Kode", d.Code, w));
        lines.AddRange(Pair("PIN", d.Pin, w));
        lines.AddRange(Pair("Kelas", d.ClassName, w));
        lines.AddRange(Pair(d.IsReplacement ? "Sisa waktu" : "Paket", d.PackageText, w));
        lines.AddRange(Pair("Harga", Fmt.Rp(d.Price), w));
        lines.AddRange(Pair("Berlaku s/d", Fmt.ToJakarta(d.ValidUntilUtc).ToString("dd-MM-yyyy HH:mm"), w));
        lines.AddRange(Pair("Operator", d.OperatorName, w));
        lines.AddRange(Pair("Waktu", Fmt.ToJakarta(d.SoldAtUtc).ToString("dd-MM-yyyy HH:mm"), w));
        lines.Add(new string('-', w));
        lines.Add(Center($"Login di PC kelas {d.ClassName}", w));
        lines.Add(Center("Simpan tiket ini", w));
        return lines;
    }

    private static string Center(string text, int w)
    {
        if (text.Length >= w) return text[..w];
        return text.PadLeft((w + text.Length) / 2).PadRight(w);
    }

    // "Label        value". If too long, the value goes on its own line(s), right side.
    private static IEnumerable<string> Pair(string label, string value, int w)
    {
        if (label.Length + 1 + value.Length <= w)
        {
            yield return label + value.PadLeft(w - label.Length);
            yield break;
        }
        yield return label;
        for (var i = 0; i < value.Length; i += w)
            yield return value.Substring(i, Math.Min(w, value.Length - i)).PadLeft(w);
    }
}

// ESC/POS bytes for a thermal printer (standard commands).
public static class EscPosBuilder
{
    public static byte[] Build(TicketDocument doc, int paperMm)
    {
        var bytes = new List<byte> { 0x1B, 0x40 };            // ESC @  = reset printer
        foreach (var line in TicketLayout.Lines(doc, paperMm))
            bytes.AddRange(Encoding.ASCII.GetBytes(line + "\n"));
        bytes.AddRange([0x1B, 0x64, 0x03]);                     // ESC d 3 = feed 3 lines
        bytes.AddRange([0x1D, 0x56, 0x42, 0x00]);               // GS V B 0 = cut paper
        return bytes.ToArray();
    }
}

// Shows the ticket on screen instead of paper (dev, and when no printer is set up).
public sealed class PreviewPrinter : ITicketPrinter
{
    public IReadOnlyList<string> LastLines { get; private set; } = [];

    public Task PrintAsync(TicketDocument doc, int paperMm, CancellationToken ct = default)
    {
        LastLines = TicketLayout.Lines(doc, paperMm);
        return Task.CompletedTask;
    }

    public Task PrintLinesAsync(IReadOnlyList<string> lines, CancellationToken ct = default)
    {
        LastLines = lines;
        return Task.CompletedTask;
    }
}
