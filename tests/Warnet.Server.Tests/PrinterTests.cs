using System.Net;
using System.Net.Sockets;
using System.Text;
using Warnet.Infrastructure;

namespace Warnet.Server.Tests;

// Printing without a real printer: a loopback "LAN printer" (127.0.0.1) that keeps the bytes, and the USB queue rules.
public class PrinterTests
{
    // A pretend network printer on this computer only. Returns the port and a task with the received bytes.
    private static (int Port, Task<byte[]> Received) FakeLanPrinter()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = Task.Run(async () =>
        {
            try
            {
                using var client = await listener.AcceptTcpClientAsync();
                using var ms = new MemoryStream();
                await client.GetStream().CopyToAsync(ms);
                return ms.ToArray();
            }
            finally { listener.Stop(); }
        });
        return (port, received);
    }

    private static async Task<PrinterService> LanPrinterAsync(TestDb t, int port, int width)
    {
        var service = new PrinterService(t.Factory, t.Time);
        await service.SaveAsync(await t.BudiOnShiftAsync(), new PrinterConfig("LAN", null, "127.0.0.1", port, width));
        return service;
    }

    [Fact]
    public async Task Receipts_reach_the_printer_with_the_saved_width_and_a_cut()
    {
        using var t = new TestDb();
        var (port, received) = FakeLanPrinter();
        var printer = await LanPrinterAsync(t, port, 80);
        Assert.Null(await printer.PrintAsync(["C3NeT", new string('-', 48), "STRUK F&B"]));
        var bytes = await received.WaitAsync(TimeSpan.FromSeconds(5));
        var text = Encoding.ASCII.GetString(bytes);
        Assert.Contains("STRUK F&B", text);
        Assert.Contains(new string('-', 48), text);
        Assert.Equal(new byte[] { 0x1D, 0x56, 0x42, 0x00 }, bytes[^4..]);   // cut at the end
    }

    [Fact]
    public async Task Paper_width_80_gives_48_characters_on_every_receipt()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var food = t.AddProduct("Indomie", 8_000, 4_000, 10);
        var sale = await t.Food.PayCashAsync(op, [new CartLine(food, 1)], null, null, 10_000);
        Assert.All(FoodService.ReceiptLines(sale, 80), l => Assert.True(l.Length <= 48));
        Assert.Contains(FoodService.ReceiptLines(sale, 80), l => l.Length == 48);
        Assert.Contains(FoodService.ReceiptLines(sale), l => l.Length == 32);   // 58 mm stays the default
    }

    [Fact]
    public async Task A_printer_that_does_not_answer_gives_a_reason_quickly()
    {
        using var t = new TestDb();
        var unused = new TcpListener(IPAddress.Loopback, 0);
        unused.Start();
        var port = ((IPEndPoint)unused.LocalEndpoint).Port;
        unused.Stop();   // nothing listens there now
        var printer = await LanPrinterAsync(t, port, 58);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal("Printer tidak menjawab.", await printer.PrintAsync(["tes"]));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task No_printer_set_means_no_warning()
    {
        using var t = new TestDb();
        Assert.Null(await new PrinterService(t.Factory, t.Time).PrintAsync(["tes"]));
    }

    [Theory]
    [InlineData(true, 0, 0, false, null)]                        // the job left the queue: handed to the printer
    [InlineData(false, 0x10, 0, false, null)]                    // printing
    [InlineData(false, 0, 0x10, false, RawPrinter.QueuedText)]   // printer: paper out
    [InlineData(false, 0, 0x80, false, RawPrinter.QueuedText)]   // printer: offline
    [InlineData(false, 0x40, 0, false, RawPrinter.QueuedText)]   // job: paper out
    [InlineData(false, 0, 0, false, "wait")]                     // still spooling: look again
    [InlineData(false, 0, 0, true, RawPrinter.QueuedText)]       // still waiting after a few seconds
    public void Usb_job_still_in_the_windows_queue_is_not_called_printed(bool gone, int job, int printer, bool timeUp, string? expected) =>
        Assert.Equal(expected, RawPrinter.JobOutcome(gone, job, printer, timeUp));
}
