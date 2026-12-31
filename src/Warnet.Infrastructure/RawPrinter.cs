using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace Warnet.Infrastructure;

// Alur 11: sends ESC/POS bytes to a thermal printer: a Windows printer (USB) through the spooler, or a LAN printer
// on port 9100. Short timeouts: the screen never hangs on a printer that is off.
public static class RawPrinter
{
    public static readonly TimeSpan LanTimeout = TimeSpan.FromSeconds(3);

    // Names of the printers installed in Windows ("POS-58", "EPSON TM-T82").
    public static IReadOnlyList<string> UsbPrinters()
    {
        const int local = 0x2, connections = 0x4;
        EnumPrinters(local | connections, null, 4, IntPtr.Zero, 0, out var needed, out _);
        if (needed == 0) return [];
        var buffer = Marshal.AllocHGlobal(needed);
        try
        {
            if (!EnumPrinters(local | connections, null, 4, buffer, needed, out _, out var count)) return [];
            var size = Marshal.SizeOf<PrinterInfo4>();
            return Enumerable.Range(0, count)
                .Select(i => Marshal.PtrToStructure<PrinterInfo4>(buffer + i * size).Name ?? "")
                .Where(n => n.Length > 0).Order().ToList();
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    // null = sent; otherwise a short reason.
    public static async Task<string?> SendAsync(string kind, string? usbName, string? ip, int port, byte[] data)
    {
        if (kind == "LAN")
        {
            try
            {
                using var client = new TcpClient();
                using var cts = new CancellationTokenSource(LanTimeout);
                await client.ConnectAsync(ip!, port, cts.Token);
                await client.GetStream().WriteAsync(data, cts.Token);
                return null;
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException or IOException) { return "Printer tidak menjawab."; }
        }
        if (string.IsNullOrWhiteSpace(usbName)) return "Printer belum dipilih.";
        return await Task.Run(() => SendUsb(usbName, data));
    }

    private static string? SendUsb(string printer, byte[] data)
    {
        if (!OpenPrinter(printer, out var handle, IntPtr.Zero)) return "Printer tidak ditemukan di Windows.";
        var mem = Marshal.AllocHGlobal(data.Length);
        try
        {
            var doc = new DocInfo { Name = "C3NeT tiket", DataType = "RAW" };
            var job = StartDocPrinter(handle, 1, doc);
            if (job == 0) return "Printer menolak (spooler).";
            bool ok;
            try
            {
                StartPagePrinter(handle);
                Marshal.Copy(data, 0, mem, data.Length);
                ok = WritePrinter(handle, mem, data.Length, out var written) && written == data.Length;
                EndPagePrinter(handle);
            }
            finally { EndDocPrinter(handle); }
            if (!ok) return "Data tidak terkirim ke printer.";
            return WatchJob(handle, job);
        }
        finally
        {
            Marshal.FreeHGlobal(mem);
            ClosePrinter(handle);
        }
    }

    // ===== Did it really print? A USB printer that is off / out of paper usually leaves the job waiting in Windows. =====

    public const string QueuedText = "Terkirim ke antrean Windows, tapi belum tercetak. Cek printer menyala dan kertas ada.";

    // Job / printer status bits (winspool).
    private const int JobError = 0x2, JobOffline = 0x20, JobPaperOut = 0x40, JobPrinted = 0x80, JobPrinting = 0x10,
        JobBlocked = 0x200, JobUserIntervention = 0x400;
    private const int PrinterPaused = 0x1, PrinterError = 0x2, PrinterPaperOut = 0x10, PrinterOffline = 0x80, PrinterNotAvailable = 0x1000,
        PrinterUserIntervention = 0x100000;

    // null = printed (or being printed); QueuedText = stuck in the queue; "wait" = look again in a moment.
    public static string? JobOutcome(bool jobGone, int jobStatus, int printerStatus, bool timeUp)
    {
        if (jobGone) return null;   // the spooler handed it to the printer
        if ((printerStatus & (PrinterPaused | PrinterError | PrinterPaperOut | PrinterOffline | PrinterNotAvailable | PrinterUserIntervention)) != 0
            || (jobStatus & (JobError | JobOffline | JobPaperOut | JobBlocked | JobUserIntervention)) != 0)
            return QueuedText;
        if ((jobStatus & (JobPrinting | JobPrinted)) != 0) return null;
        return timeUp ? QueuedText : "wait";
    }

    // Looks at the job for up to 4 seconds (runs on a background thread, never on the screen thread). Never deletes jobs.
    private static string? WatchJob(IntPtr handle, int job)
    {
        for (var i = 0; ; i++)
        {
            var gone = !TryJobStatus(handle, job, out var jobStatus);
            var outcome = JobOutcome(gone, jobStatus, PrinterStatus(handle), timeUp: i >= 16);
            if (outcome != "wait") return outcome;
            Thread.Sleep(250);
        }
    }

    private static bool TryJobStatus(IntPtr handle, int job, out int status)
    {
        status = 0;
        GetJob(handle, job, 1, IntPtr.Zero, 0, out var needed);
        if (needed <= 0) return false;   // the job is no longer in the queue
        var buf = Marshal.AllocHGlobal(needed);
        try
        {
            if (!GetJob(handle, job, 1, buf, needed, out _)) return false;
            status = Marshal.PtrToStructure<JobInfo1>(buf).Status;
            return true;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    private static int PrinterStatus(IntPtr handle)
    {
        var buf = Marshal.AllocHGlobal(4);
        try { return GetPrinter(handle, 6, buf, 4, out _) ? Marshal.ReadInt32(buf) : 0; }
        finally { Marshal.FreeHGlobal(buf); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobInfo1
    {
        public int JobId;
        public IntPtr PrinterName, MachineName, UserName, Document, Datatype, StatusText;
        public int Status, Priority, Position, TotalPages, PagesPrinted;
    }

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool GetJob(IntPtr handle, int jobId, int level, IntPtr buffer, int size, out int needed);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool GetPrinter(IntPtr handle, int level, IntPtr buffer, int size, out int needed);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PrinterInfo4
    {
        public string? Name;
        public string? Server;
        public int Attributes;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private sealed class DocInfo
    {
        public string? Name;
        public string? OutputFile;
        public string? DataType;
    }

    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumPrinters(int flags, string? name, int level, IntPtr buffer, int size, out int needed, out int returned);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinter(string name, out IntPtr handle, IntPtr defaults);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr handle);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int StartDocPrinter(IntPtr handle, int level, [In] DocInfo doc);   // the job id (0 = refused)
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr handle, IntPtr bytes, int count, out int written);
}
