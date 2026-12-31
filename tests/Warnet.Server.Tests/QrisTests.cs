using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server.Tests;

public class QrisTests
{
    private static readonly SaleRequest VipSixHours = new(SaleKind.GuestTicket, 3, 6);

    [Theory]
    [InlineData("settlement", PaymentStatus.Paid)]
    [InlineData("capture", PaymentStatus.Paid)]
    [InlineData("pending", PaymentStatus.Pending)]
    [InlineData("expire", PaymentStatus.Expired)]
    [InlineData("cancel", PaymentStatus.Cancelled)]
    [InlineData("deny", PaymentStatus.Failed)]
    [InlineData("failure", PaymentStatus.Failed)]
    [InlineData(null, PaymentStatus.Pending)]
    public void Midtrans_status_mapping(string? midtrans, PaymentStatus expected)
    {
        Assert.Equal(expected, MidtransClient.MapStatus(midtrans));
    }

    [Fact]
    public async Task Qris_paid_once_even_if_polled_twice()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var payment = await t.Sales.StartQrisAsync(op, VipSixHours);
        Assert.Equal("00020101021226FAKEQR", payment.QrString);
        Assert.StartsWith("WRN-20261221-", payment.OrderId);

        var (pending, _) = await t.Sales.CheckQrisAsync(payment.Id, "Budi");
        Assert.Equal(PaymentStatus.Pending, pending);

        t.Midtrans.TransactionStatus = "settlement";
        var (paid, result) = await t.Sales.CheckQrisAsync(payment.Id, "Budi");
        var (again, _) = await t.Sales.CheckQrisAsync(payment.Id, "Budi");

        Assert.Equal(PaymentStatus.Paid, paid);
        Assert.NotNull(result?.Ticket);
        Assert.Equal(PaymentStatus.Paid, again);
        using var db = t.Db();
        var ledger = await db.LedgerEntries.SingleAsync();
        Assert.Equal(LedgerSource.BillingQris, ledger.Source);
        Assert.Equal(1, await db.GuestTickets.CountAsync());
    }

    [Fact]
    public async Task Fulfil_twice_makes_only_one_ledger_entry()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var payment = await t.Sales.StartQrisAsync(op, VipSixHours);

        await t.Sales.SimulateQrisPaidAsync(payment.Id, "Budi");
        var second = await t.Sales.SimulateQrisPaidAsync(payment.Id, "Budi");

        Assert.Null(second.Ticket);
        using var db = t.Db();
        Assert.Equal(1, await db.LedgerEntries.CountAsync());
    }

    [Fact]
    public async Task Expired_qris_gives_no_income()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var payment = await t.Sales.StartQrisAsync(op, VipSixHours);

        t.Midtrans.TransactionStatus = "expire";
        var (status, result) = await t.Sales.CheckQrisAsync(payment.Id, "Budi");

        Assert.Equal(PaymentStatus.Expired, status);
        Assert.Null(result);
        using var db = t.Db();
        Assert.Equal(0, await db.LedgerEntries.CountAsync());
    }

    [Fact]
    // Since 28 Oct 2026 Midtrans signs with a separate Signature Secret Key: signature_key is not checked any more.
    // The status we fetch ourselves (HTTPS, our key, our order id + amount) is what counts (see MidtransStatusTests).
    public async Task Signature_not_made_with_our_server_key_does_not_block_a_real_payment()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var payment = await t.Sales.StartQrisAsync(op, VipSixHours);

        t.Midtrans.TransactionStatus = "settlement";
        t.Midtrans.BadSignature = true;
        var (status, _) = await t.Sales.CheckQrisAsync(payment.Id, "Budi");

        Assert.Equal(PaymentStatus.Paid, status);
        using var db = t.Db();
        Assert.Equal(1, await db.LedgerEntries.CountAsync());
    }

    [Fact]
    public async Task Cancel_qris_gives_no_income()
    {
        using var t = new TestDb();
        var op = await t.BudiOnShiftAsync();
        var payment = await t.Sales.StartQrisAsync(op, VipSixHours);

        await t.Sales.CancelQrisAsync(payment.Id);

        using var db = t.Db();
        Assert.Equal(PaymentStatus.Cancelled, (await db.Payments.SingleAsync()).Status);
        Assert.Equal(0, await db.LedgerEntries.CountAsync());
    }
}
