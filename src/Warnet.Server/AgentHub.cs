using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Warnet.Contracts;
using Warnet.Core;

namespace Warnet.Server;

// The door for customer PCs: ws://localhost:5000/hubs/agent. Every method forwards to AgentService.
public sealed class AgentHub(AgentService agents, HeartbeatMonitor heartbeats) : Hub<IAgentClient>
{
    public static string Group(int pcId) => $"pc-{pcId}";

    private int PcId => Context.Items.TryGetValue("pcId", out var id) && id is int pcId
        ? pcId : throw new HubException("Kirim Hello dulu.");

    public async Task<HelloResult> Hello(AgentHello hello)
    {
        if (await agents.HelloAsync(hello) is not { } pcId)
            return new HelloResult(false, $"PC {hello.PcNumber} tidak dikenal / token salah.", null);
        Context.Items["pcId"] = pcId;
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(pcId));
        heartbeats.Beat(pcId);
        return new HelloResult(true, null, await agents.GetStateAsync(pcId));
    }

    public void Heartbeat() => heartbeats.Beat(PcId);
    public Task<LoginResult> LoginTicket(TicketLogin login) => agents.LoginTicketAsync(PcId, login.Code, login.Pin);
    public Task<List<HourPrice>> GetPrices() => agents.GetPricesAsync(PcId);
    public Task<QuoteDto> Quote(int hours) => agents.QuoteAsync(PcId, hours);
    public Task<PurchaseResult> RequestPurchase(PurchaseRequest req) => agents.RequestPurchaseAsync(PcId, req);
    public Task CancelPurchase() => agents.CancelPurchaseAsync(PcId);
    public Task Logout() => agents.LogoutAsync(PcId);
#if DEBUG
    public Task SimulateQrisPaid() => agents.SimulateQrisPaidAsync(PcId);
#endif
}

// Pushes news to the PCs: state every second, warnings, payment done / failed.
public sealed class AgentNotifier(
    IHubContext<AgentHub, IAgentClient> hub, AgentService agents, HeartbeatMonitor heartbeats,
    SessionTicker ticker, SaleService sales, OrderService orders) : IHostedService
{
    public Task StartAsync(CancellationToken ct)
    {
        ticker.Ticked += PushStates;
        ticker.Warned += OnWarned;
        sales.Paid += OnPaid;
        orders.Closed += OnFailed;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        ticker.Ticked -= PushStates;
        ticker.Warned -= OnWarned;
        sales.Paid -= OnPaid;
        orders.Closed -= OnFailed;
        return Task.CompletedTask;
    }

    public void OnFailed(int pcId, string reason) => _ = Safe(() => hub.Clients.Group(AgentHub.Group(pcId)).PurchaseFailed(reason));

    private void PushStates() => _ = Safe(async () =>
    {
        foreach (var pcId in heartbeats.OnlinePcIds())
            await hub.Clients.Group(AgentHub.Group(pcId)).PcState(await agents.GetStateAsync(pcId));
    });

    private void OnWarned(int pcId, int minutes) => _ = Safe(() => hub.Clients.Group(AgentHub.Group(pcId)).ShowWarning(minutes));

    private void OnPaid(Payment p)
    {
        if (p.Kind == SaleKind.AddToSession && p.PcId is { } pcId)
            _ = Safe(() => hub.Clients.Group(AgentHub.Group(pcId)).PurchaseCompleted(new PurchaseCompletedDto(p.Hours, p.Amount)));
    }

    private static async Task Safe(Func<Task> send)
    {
        try { await send(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"AgentNotifier: {ex.Message}"); }
    }
}

// Checks QRIS shown on customer PCs every 3 s (the operator dialog polls its own QRIS).
public sealed class PaymentPoller(
    IDbContextFactory<Infrastructure.WarnetDbContext> dbFactory,
    TimeProvider time, SaleService sales, AgentNotifier notifier) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3), time);
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                await using var db = await dbFactory.CreateDbContextAsync(ct);
                var open = await db.Payments
                    .Where(p => p.Status == PaymentStatus.Pending && p.Method == PaymentMethod.Qris
                        && p.Kind == SaleKind.AddToSession && p.PcId != null)
                    .Select(p => new { p.Id, PcId = p.PcId!.Value })
                    .ToListAsync(ct);

                foreach (var p in open)
                {
                    var (status, _) = await sales.CheckQrisAsync(p.Id, "");
                    if (status is PaymentStatus.Expired or PaymentStatus.Cancelled or PaymentStatus.Failed)
                        notifier.OnFailed(p.PcId, status == PaymentStatus.Expired ? "QRIS kedaluwarsa." : "QRIS gagal / dibatalkan.");
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"PaymentPoller: {ex.Message}"); }
        }
    }
}
