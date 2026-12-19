using Microsoft.EntityFrameworkCore;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

// One line on the "Pesanan Tunai" page.
// Kind + member name: "member: nanda · Beli 10 Jam (member)", or tag "MEMBER BARU" for a registration.
public sealed record OrderLine(int Id, string Code, int PcNumber, string ClassName, int Hours, long Amount, DateTime ExpiresAtUtc,
    OrderKind Kind = OrderKind.TopUp, string? MemberName = null);

// Cash orders made on a PC ("Bayar Tunai"). TERIMA is in SaleService.AcceptOrderAsync.
public sealed class OrderService(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider time)
{
    // Raised when an order is closed without payment (rejected / expired): the PC is told.
    public event Action<int, string>? Closed; // pcId, reason

    public async Task<IReadOnlyList<OrderLine>> ListOpenAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        return await (from o in db.PendingOrders
                      where o.Status == OrderStatus.Pending && o.ExpiresAtUtc > now
                      join pc in db.Pcs on o.PcId equals pc.Id
                      join c in db.PcClasses on o.PcClassId equals c.Id
                      orderby o.CreatedAtUtc
                      select new OrderLine(o.Id, o.Code, pc.Number, c.Name, o.Hours, o.Amount, o.ExpiresAtUtc, o.Kind,
                          o.Kind == OrderKind.MemberRegister ? o.Username
                          : db.Members.Where(m => m.Id == o.MemberId).Select(m => m.Username).FirstOrDefault())).ToListAsync();
    }

    public async Task<int> CountOpenAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        return await db.PendingOrders.CountAsync(o => o.Status == OrderStatus.Pending && o.ExpiresAtUtc > now);
    }

    // "Tolak": no income, reason is required and audited.
    public async Task RejectAsync(OperatorSession op, int orderId, string reason)
    {
        var who = op.Operator ?? throw new InvalidOperationException("Operator belum login.");
        await using var db = await dbFactory.CreateDbContextAsync();
        var order = await db.PendingOrders.SingleAsync(o => o.Id == orderId);
        order.Reject(who.Id, reason);
        db.AuditLogs.Add(new AuditLog(time.GetUtcNow().UtcDateTime, who.Id, AuditActions.OrderRejected,
            $"pesanan {order.Code}: {order.RejectReason}"));
        await db.SaveChangesAsync();
        Closed?.Invoke(order.PcId, $"Pesanan {order.Code} ditolak kasir: {order.RejectReason}");
    }

    // Called every second by the ticker: orders older than 15 minutes are expired.
    public async Task ExpireDueAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var now = time.GetUtcNow().UtcDateTime;
        var due = await db.PendingOrders.Where(o => o.Status == OrderStatus.Pending && o.ExpiresAtUtc <= now).ToListAsync();
        foreach (var o in due)
        {
            o.Expire();
            db.AuditLogs.Add(new AuditLog(now, null, AuditActions.OrderExpired, $"pesanan {o.Code}"));
        }
        await db.SaveChangesAsync();
        foreach (var o in due) Closed?.Invoke(o.PcId, $"Pesanan {o.Code} kedaluwarsa (lebih dari 15 menit).");
    }
}
