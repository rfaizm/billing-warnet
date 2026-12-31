using System.Net;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server.Tests;

// The answers of the real Midtrans QRIS sandbox: pending (201), settlement (200), expire, 404, 401, 5xx, bad signature.
// A doubtful answer never pays, never closes by the clock, and is shown (LastCheck).
public class MidtransStatusTests
{
    private static readonly SaleRequest Regular1 = new(SaleKind.GuestTicket, 1, 1);

    private static async Task<(TestDb T, Payment P)> OpenQrisAsync()
    {
        var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var p = await t.Sales.StartQrisAsync(op, Regular1);
        return (t, p);
    }

    private static string Gross(Payment p) => $"{p.Amount}.00";

    [Fact]
    public async Task Pending_then_settlement_pays_once()
    {
        var (t, p) = await OpenQrisAsync();
        using var _ = t;
        t.Midtrans.Status = id => (HttpStatusCode.OK, FakeMidtrans.RealisticStatus(id, "201", "pending", Gross(p)));
        Assert.Equal(PaymentStatus.Pending, (await t.Sales.CheckQrisAsync(p.Id, "Budi")).Status);
        Assert.True(t.Sales.LastCheck(p.Id)!.Trusted);
        Assert.Equal("pending", t.Sales.LastCheck(p.Id)!.TransactionStatus);

        t.Midtrans.Status = id => (HttpStatusCode.OK, FakeMidtrans.RealisticStatus(id, "200", "settlement", Gross(p)));
        var paid = await t.Sales.CheckQrisAsync(p.Id, "Budi");
        Assert.Equal(PaymentStatus.Paid, paid.Status);
        Assert.NotNull(paid.Result);
        Assert.Equal(PaymentStatus.Paid, (await t.Sales.CheckQrisAsync(p.Id, "Budi")).Status);
        using var db = t.Db();
        Assert.Single(db.LedgerEntries.Where(l => l.PaymentId == p.Id));
    }

    [Fact]
    public async Task Expire_closes_without_income()
    {
        var (t, p) = await OpenQrisAsync();
        using var _ = t;
        t.Midtrans.Status = id => (HttpStatusCode.OK, FakeMidtrans.RealisticStatus(id, "407", "expire", Gross(p)));
        Assert.Equal(PaymentStatus.Expired, (await t.Sales.CheckQrisAsync(p.Id, "Budi")).Status);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, """{"status_code":"404","status_message":"Transaction doesn't exist."}""", "404")]
    [InlineData(HttpStatusCode.Unauthorized, """{"status_code":"401","status_message":"Unknown Merchant server_key/id"}""", "401")]
    [InlineData(HttpStatusCode.InternalServerError, "<html>Internal Server Error</html>", "tidak dikenali")]
    [InlineData(HttpStatusCode.ServiceUnavailable, """{"status_code":"503","status_message":"Service unavailable"}""", "bermasalah")]
    public async Task Doubtful_answers_are_shown_and_never_expire_the_qris(HttpStatusCode http, string body, string shown)
    {
        var (t, p) = await OpenQrisAsync();
        using var _ = t;
        t.Midtrans.Status = _ => (http, body);
        t.Time.Advance(TimeSpan.FromMinutes(20));   // long past the 10 minutes
        Assert.Equal(PaymentStatus.Pending, (await t.Sales.CheckQrisAsync(p.Id, "Budi")).Status);
        var last = t.Sales.LastCheck(p.Id)!;
        Assert.False(last.Trusted);
        Assert.Contains(shown, last.Error);
        await Assert.ThrowsAsync<InvalidOperationException>(() => t.Sales.CancelQrisAsync(p.Id));   // stays open
        using var db = t.Db();
        Assert.Equal(PaymentStatus.Pending, db.Payments.Single(x => x.Id == p.Id).Status);
    }

    [Fact]
    public async Task Settlement_signed_with_the_separate_signature_secret_key_is_paid()
    {
        // Faiz's sandbox test 31 Dec: Midtrans signs with its "Signature Secret Key" (not our Server Key) since 28 Oct 2026.
        var (t, p) = await OpenQrisAsync();
        using var _ = t;
        t.Midtrans.Status = id => (HttpStatusCode.OK, FakeMidtrans.RealisticStatus(id, "200", "settlement", Gross(p), key: "signature-secret-key"));
        Assert.Equal(PaymentStatus.Paid, (await t.Sales.CheckQrisAsync(p.Id, "Budi")).Status);
    }

    [Theory]
    [InlineData("order", "order lain")]
    [InlineData("amount", "Jumlah")]
    [InlineData("currency", "IDR")]
    [InlineData("type", "QRIS")]
    [InlineData("fraud", "menandai")]
    public async Task Settlement_about_something_else_is_not_paid_and_shown(string wrong, string shown)
    {
        var (t, p) = await OpenQrisAsync();
        using var _ = t;
        t.Midtrans.Status = id =>
        {
            var body = FakeMidtrans.RealisticStatus(wrong == "order" ? "WRN-20261221-999" : id, "200", "settlement", wrong == "amount" ? "80000.00" : Gross(p));
            body = wrong switch
            {
                "currency" => body.Replace("\"IDR\"", "\"USD\""),
                "type" => body.Replace("\"qris\"", "\"gopay\""),
                "fraud" => body.Replace("\"accept\"", "\"deny\""),
                _ => body
            };
            return (HttpStatusCode.OK, body);
        };
        Assert.Equal(PaymentStatus.Pending, (await t.Sales.CheckQrisAsync(p.Id, "Budi")).Status);
        Assert.Contains(shown, t.Sales.LastCheck(p.Id)!.Error);
        using var db = t.Db();
        Assert.False(db.LedgerEntries.Any(l => l.PaymentId == p.Id));
    }

    [Fact]
    public async Task An_answer_from_another_host_is_not_trusted()
    {
        var (t, p) = await OpenQrisAsync();
        using var _ = t;
        t.Midtrans.Status = id => (HttpStatusCode.OK, FakeMidtrans.RealisticStatus(id, "200", "settlement", Gross(p)));
        t.Midtrans.AnsweredBy = new HttpRequestMessage(HttpMethod.Get, "https://midtrans.example.net/v2/x/status");
        Assert.Equal(PaymentStatus.Pending, (await t.Sales.CheckQrisAsync(p.Id, "Budi")).Status);
        Assert.Contains("bukan dari", t.Sales.LastCheck(p.Id)!.Error);
    }

    [Fact]
    public async Task Poll_cek_sekarang_and_recheck_at_once_complete_the_sale_once()
    {
        var (t, p) = await OpenQrisAsync();
        using var _ = t;
        t.Midtrans.Status = id => (HttpStatusCode.OK, FakeMidtrans.RealisticStatus(id, "200", "settlement", Gross(p)));
        await Task.WhenAll(t.Sales.CheckQrisAsync(p.Id, "Budi"), t.Sales.CheckQrisAsync(p.Id, "Budi"), t.Sales.CheckQrisAsync(p.Id, ""), t.Sales.RecheckClosedQrisAsync());
        using var db = t.Db();
        Assert.Single(db.LedgerEntries.Where(l => l.PaymentId == p.Id));
        Assert.Single(db.GuestTickets);
    }

    [Fact]
    public async Task Cancel_refused_because_just_paid_completes_the_sale()
    {
        var (t, p) = await OpenQrisAsync();
        using var _ = t;
        var calls = 0;
        t.Midtrans.Status = id => (HttpStatusCode.OK, ++calls == 1
            ? FakeMidtrans.RealisticStatus(id, "201", "pending", Gross(p))
            : FakeMidtrans.RealisticStatus(id, "200", "settlement", Gross(p)));
        t.Midtrans.CancelBody = """{"status_code":"412","status_message":"Merchant cannot modify the status of the transaction"}""";
        Assert.Equal(PaymentStatus.Paid, await t.Sales.CancelQrisAsync(p.Id));
    }

    [Fact]
    public async Task A_qris_closed_here_but_paid_at_midtrans_is_reported()
    {
        var (t, p) = await OpenQrisAsync();
        using var _ = t;
        t.Midtrans.Status = id => (HttpStatusCode.OK, FakeMidtrans.RealisticStatus(id, "201", "pending", Gross(p)));
        Assert.Equal(PaymentStatus.Cancelled, await t.Sales.CancelQrisAsync(p.Id));
        t.Midtrans.Status = id => (HttpStatusCode.OK, FakeMidtrans.RealisticStatus(id, "200", "settlement", Gross(p)));
        await t.Sales.RecheckClosedQrisAsync();
        var lost = Assert.Single(t.Sales.PaidAfterCloseList());
        Assert.Equal(p.Id, lost.PaymentId);
        await t.Sales.RecheckClosedQrisAsync();
        Assert.Single(t.Sales.PaidAfterCloseList());   // once
        using var db = t.Db();
        Assert.Equal(PaymentStatus.Cancelled, db.Payments.Single(x => x.Id == p.Id).Status);   // never completed automatically
    }
}
