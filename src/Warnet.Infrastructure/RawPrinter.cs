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
            if (!StartDocPrinter(handle, 1, doc)) return "Printer menolak (spooler).";
            try
            {
                StartPagePrinter(handle);
                Marshal.Copy(data, 0, mem, data.Length);
                var ok = WritePrinter(handle, mem, data.Length, out var written) && written == data.Length;
                EndPagePrinter(handle);
                return ok ? null : "Data tidak terkirim ke printer.";
            }
            finally { EndDocPrinter(handle); }
        }
        finally
        {
            Marshal.FreeHGlobal(mem);
            ClosePrinter(handle);
        }
    }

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
    private static extern bool StartDocPrinter(IntPtr handle, int level, [In] DocInfo doc);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr handle);
    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr handle, IntPtr bytes, int count, out int written);
}
