using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Warnet.Contracts;
using Warnet.Core;

namespace Warnet.Server;

// The door for customer PCs: ws://localhost:5000/hubs/agent. Every method forwards to AgentService.
public sealed class AgentHub(AgentService agents, HeartbeatMonitor heartbeats, PcControlService control, PcLive live) : Hub<IAgentClient>
{
    public static string Group(int pcId) => $"pc-{pcId}";

    // The key is unknown (released / replaced): the PC forgets it and shows "Belum terdaftar" again.
    public const string UnpairedError = "unpaired";
    public const string NotReadyError = "Server belum siap (setup / pulihkan backup). Coba lagi sebentar.";

    private int PcId => Context.Items.TryGetValue("pcId", out var id) && id is int pcId
        ? pcId : throw new HubException("Kirim Hello dulu.");

    public async Task<HelloResult> Hello(AgentHello hello)
    {
        if (await agents.HelloAsync(hello) is not { } pcId)
            return new HelloResult(false, hello.Token is not { Length: > 0 } ? $"PC {hello.PcNumber} tidak dikenal / token salah."
                // A new / empty database (setup or "Pulihkan dari backup" not done yet): never tell PCs to forget their key,
                // they keep trying and connect again once the backup is restored.
                : await agents.IsSetUpAsync() ? UnpairedError : NotReadyError, null);
        Context.Items["pcId"] = pcId;
        live.SetVersion(pcId, hello.Version);   // Alur 11: dashboard badge when it differs from this app
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(pcId));
        heartbeats.Beat(pcId);
        await control.AgentConnectedAsync(pcId);   // back after a restart: the session continues
        return new HelloResult(true, null, await agents.GetStateAsync(pcId), await control.BlocklistAsync());
    }

    // Alur 6: apps running on the PC (for "Blokir" in the panel).
    public void ReportApps(List<string> exeNames) => live.SetApps(PcId, exeNames ?? []);

    // Alur 8: food from the PC (QRIS only)
    public Task<FoodMenuDto> GetFoodMenu() => agents.FoodMenuAsync(PcId);
    public Task<FoodOrderResult> OrderFood(FoodOrderRequest req) => agents.OrderFoodAsync(PcId, req);
    public Task CancelFood() => agents.CancelFoodAsync(PcId);
#if DEBUG
    public Task SimulateFoodPaid() => agents.SimulateFoodPaidAsync(PcId);
#endif

    public void Heartbeat() => heartbeats.Beat(PcId);
    public Task<LoginResult> LoginTicket(TicketLogin login) => agents.LoginTicketAsync(PcId, login.Code, login.Pin);
    public Task<List<HourPrice>> GetPrices() => agents.GetPricesAsync(PcId);
    public Task<QuoteDto> Quote(int hours) => agents.QuoteAsync(PcId, hours);
    public Task<PurchaseResult> RequestPurchase(PurchaseRequest req) => agents.RequestPurchaseAsync(PcId, req);
    public Task CancelPurchase() => agents.CancelPurchaseAsync(PcId);
    public Task Logout() => agents.LogoutAsync(PcId);

    // Alur 4: members
    public Task<LoginResult> LoginMember(MemberLogin login) => agents.LoginMemberAsync(PcId, login.Username, login.Password);
    public Task<LoginResult> ChangeMemberPassword(ChangePasswordRequest req) => agents.ChangeMemberPasswordAsync(PcId, req);
    public Task<LoginResult> StartMemberSession() => agents.StartMemberSessionAsync(PcId);
    public Task LeaveMemberHome() => agents.LeaveMemberHomeAsync(PcId);
    public Task<List<HourPrice>> GetRegisterPrices() => agents.GetRegisterPricesAsync(PcId);
    public Task<PurchaseResult> RequestRegister(RegisterRequest req) => agents.RequestRegisterAsync(PcId, req);
#if DEBUG
    public Task SimulateQrisPaid() => agents.SimulateQrisPaidAsync(PcId);
#endif
}

// Pushes news to the PCs: state every second, warnings, payment done / failed.
public sealed class AgentNotifier(
    IHubContext<AgentHub, IAgentClient> hub, AgentService agents, HeartbeatMonitor heartbeats,
    SessionTicker ticker, SaleService sales, OrderService orders, PcControlService control, FoodService food,
    PairingService? pairing = null) : IHostedService
{
    public Task StartAsync(CancellationToken ct)
    {
        ticker.Ticked += PushStates;
        ticker.Warned += OnWarned;
        sales.Paid += OnPaid;
        orders.Closed += OnFailed;
        control.CommandRequested += OnCommand;
        control.BlocklistChanged += OnBlocklist;
        if (pairing is not null) pairing.Unpaired += OnUnpaired;
        return Task.CompletedTask;
    }

    private void OnUnpaired(int pcId) => OnCommand(pcId, AgentCommand.Unpaired);

    public Task StopAsync(CancellationToken ct)
    {
        ticker.Ticked -= PushStates;
        ticker.Warned -= OnWarned;
        sales.Paid -= OnPaid;
        orders.Closed -= OnFailed;
        control.CommandRequested -= OnCommand;
        control.BlocklistChanged -= OnBlocklist;
        if (pairing is not null) pairing.Unpaired -= OnUnpaired;
        return Task.CompletedTask;
    }

    private void OnCommand(int pcId, AgentCommand command) => _ = Safe(() => hub.Clients.Group(AgentHub.Group(pcId)).Command(command));
    private void OnBlocklist(List<string> exeNames) => _ = Safe(() => hub.Clients.All.Blocklist(exeNames));

    public void OnFailed(int pcId, string reason) => _ = Safe(() => hub.Clients.Group(AgentHub.Group(pcId)).PurchaseFailed(reason));

    private void PushStates() => _ = Safe(async () =>
    {
        var online = heartbeats.OnlinePcIds().ToList();
        if (online.Count == 0) return;
        foreach (var (pcId, state) in await agents.GetStatesAsync(online))   // all online PCs in one go
            await hub.Clients.Group(AgentHub.Group(pcId)).PcState(state);
    });

    private void OnWarned(int pcId, int minutes) => _ = Safe(() => hub.Clients.Group(AgentHub.Group(pcId)).ShowWarning(minutes));

    private void OnPaid(Payment p)
    {
        _ = Safe(() => control.OnPaidAsync(p));   // Alur 6d: "sesi tunggu" -> wake the PC
        if (p.Kind == SaleKind.Food && p.PcId is { } foodPc)   // Alur 8: "Pesanan diterima, akan diantar ke PC 07"
        {
            _ = Safe(async () =>
            {
                var r = await food.ResultAsync(p.Id);
                var text = r.Order.StockShort
                    ? $"Pembayaran {r.Order.No} diterima, tapi stok kurang. Operator akan menghubungi kamu."
                    : $"Pesanan diterima, akan diantar ke {r.Order.Destination} · {r.Order.No}";
                await hub.Clients.Group(AgentHub.Group(foodPc)).PurchaseCompleted(new PurchaseCompletedDto(0, p.Amount, text));
            });
            return;
        }
        if (!AgentService.PcQrisKinds.Contains(p.Kind) || p.PcId is not { } pcId) return;
        var message = p.Kind switch
        {
            SaleKind.MemberRegister => $"🎉 Akun {p.Username} dibuat. Selamat main!",
            SaleKind.MemberBuy when p.Method == PaymentMethod.Cash => $"✓ Kasir sudah terima pembayaran. +{p.Hours} Jam masuk ke akunmu.",
            SaleKind.MemberBuy => $"✓ Pembayaran berhasil. +{p.Hours} Jam masuk ke akunmu.",
            _ => null
        };
        _ = Safe(() => hub.Clients.Group(AgentHub.Group(pcId)).PurchaseCompleted(new PurchaseCompletedDto(p.Hours, p.Amount, message)));
    }

    private static async Task Safe(Func<Task> send)
    {
        try { await send(); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"AgentNotifier: {ex.Message}"); }
    }
}

// Checks QRIS shown on customer PCs every 3 s (the operator dialog polls its own QRIS).
// Alur 10: also every other open QRIS (an operator QRIS left open when the internet dropped or the app restarted),
// so each one is settled exactly once as soon as the gateway can be asked again. Nothing is asked while offline.
public sealed class PaymentPoller(
    IDbContextFactory<Infrastructure.WarnetDbContext> dbFactory,
    TimeProvider time, SaleService sales, AgentNotifier notifier) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3), time);
        var tick = 0;
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                if (!sales.InternetOnline) continue;
                // At start and every 2 minutes: a QRIS closed here but paid at Midtrans is never lost (Dashboard warning).
                if (tick++ % 40 == 0) await sales.RecheckClosedQrisAsync(ct);
                await using var db = await dbFactory.CreateDbContextAsync(ct);
                // Every open QRIS (PC, food, operator): after an app restart / internet return it is finished or released here.
                // An operator QRIS still shown in its dialog is checked by the dialog too: completing twice is impossible.
                var now = time.GetUtcNow().UtcDateTime;
                var open = await db.Payments
                    .Where(p => p.Status == PaymentStatus.Pending && p.Method == PaymentMethod.Qris
                        && ((AgentService.PcQrisKinds.Contains(p.Kind) && p.PcId != null) || p.Kind == SaleKind.Food || p.ExpiresAtUtc < now))
                    .Select(p => new { p.Id, p.PcId, p.Kind })
                    .ToListAsync(ct);

                foreach (var p in open)
                {
                    var (status, _) = await sales.CheckQrisAsync(p.Id, "");
                    if (p.PcId is { } pcId && status is PaymentStatus.Expired or PaymentStatus.Cancelled or PaymentStatus.Failed)
                        notifier.OnFailed(pcId, (p.Kind == SaleKind.Food ? "Pesan makanan: " : "") + (status == PaymentStatus.Expired ? "QRIS kedaluwarsa." : "QRIS gagal / dibatalkan."));
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"PaymentPoller: {ex.Message}"); }
        }
    }
}
