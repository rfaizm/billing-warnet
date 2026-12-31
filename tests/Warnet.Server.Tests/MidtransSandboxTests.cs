using System.Text.Json.Nodes;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server.Tests;

// Midtrans sandbox ("Uji coba"): the QR picture link for the Midtrans QRIS simulator, and keys without permission.
public class MidtransSandboxTests
{
    private static readonly SaleRequest Regular1 = new(SaleKind.GuestTicket, 1, 1);

    [Fact]
    public async Task Sandbox_qris_keeps_the_picture_link_until_paid_cancelled_or_expired()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var p = await t.Sales.StartQrisAsync(op, Regular1);
        Assert.Equal("https://api.sandbox.midtrans.com/v2/qris/test/qr-code", t.Sales.TestQrUrl(p.Id));
        Assert.Contains(t.Sales.OpenTestQrs(), q => q.PaymentId == p.Id && q.Amount == p.Amount);

        await t.Sales.CancelQrisAsync(p.Id);
        Assert.Null(t.Sales.TestQrUrl(p.Id));

        var p2 = await t.Sales.StartQrisAsync(op, Regular1);
        t.Midtrans.TransactionStatus = "expire";
        await t.Sales.CheckQrisAsync(p2.Id, "Budi");
        Assert.Null(t.Sales.TestQrUrl(p2.Id));

        var p3 = await t.Sales.StartQrisAsync(op, Regular1);
        t.Midtrans.TransactionStatus = "settlement";
        var paid = await t.Sales.CheckQrisAsync(p3.Id, "Budi");
        Assert.Equal(PaymentStatus.Paid, paid.Status);
        Assert.Null(t.Sales.TestQrUrl(p3.Id));
    }

    [Fact]
    public async Task Never_in_mode_asli()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        t.MidtransClient.Use(new MidtransOptions(TestDb.FakeServerKey, IsProduction: true));
        var p = await t.Sales.StartQrisAsync(op, Regular1);
        Assert.Null(t.Sales.TestQrUrl(p.Id));
        Assert.Empty(t.Sales.OpenTestQrs());
    }

    [Fact]
    public void Only_https_links_on_midtrans_com_and_v2_first()
    {
        JsonNode Charge(string actions) => JsonNode.Parse($$"""{"actions":{{actions}}}""")!;
        Assert.Equal("https://api.sandbox.midtrans.com/v2/qris/a/qr-code-v2", MidtransClient.QrImageUrl(Charge(
            """[{"name":"generate-qr-code","url":"https://api.sandbox.midtrans.com/v2/qris/a/qr-code"},{"name":"generate-qr-code-v2","url":"https://api.sandbox.midtrans.com/v2/qris/a/qr-code-v2"}]""")));
        Assert.Null(MidtransClient.QrImageUrl(Charge("""[{"name":"generate-qr-code","url":"http://api.sandbox.midtrans.com/x"}]""")));
        Assert.Null(MidtransClient.QrImageUrl(Charge("""[{"name":"generate-qr-code","url":"https://midtrans.com.evil.example/x"}]""")));
        Assert.Null(MidtransClient.QrImageUrl(Charge("""[{"name":"deeplink-redirect","url":"https://api.sandbox.midtrans.com/x"}]""")));
        Assert.Null(MidtransClient.QrImageUrl(JsonNode.Parse("{}")!));
    }

    [Fact]
    public async Task No_picture_link_still_works_without_the_button()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        t.Midtrans.QrActionsJson = null;
        var p = await t.Sales.StartQrisAsync(op, Regular1);
        Assert.Equal("00020101021226FAKEQR", p.QrString);
        Assert.Null(t.Sales.TestQrUrl(p.Id));
    }

    [Fact]
    public async Task A_key_without_permission_gets_a_clear_message()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        t.Midtrans.Forbidden = true;
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => t.Sales.StartQrisAsync(op, Regular1));
        Assert.Equal(MidtransClient.NoPermissionText, ex.Message);
        Assert.Equal(MidtransClient.NoPermissionText, await t.MidtransClient.TestKeyAsync("SB-Mid-server-restricted", production: false));
    }
}

// Order ids are unique per charge, also when payment numbers restart (new database, older backup restored).
public class OrderIdTests
{
    [Fact]
    public async Task Same_payment_number_in_two_databases_gives_two_order_ids()
    {
        using var a = new TestDb();
        using var b = new TestDb();
        var pa = await a.Sales.StartQrisAsync(await a.BudiOnShiftAsync(), new SaleRequest(SaleKind.GuestTicket, 1, 1));
        var pb = await b.Sales.StartQrisAsync(await b.BudiOnShiftAsync(), new SaleRequest(SaleKind.GuestTicket, 1, 1));
        Assert.Equal(pa.Id, pb.Id);
        Assert.NotEqual(pa.OrderId, pb.OrderId);
        Assert.Matches(@"^WRN-20261221-\d+-[a-z2-9]{6}$", pa.OrderId);
        Assert.True(pa.OrderId!.Length <= 50);
        Assert.Matches(@"^[A-Za-z0-9\-_.~]+$", pa.OrderId);
    }
}
