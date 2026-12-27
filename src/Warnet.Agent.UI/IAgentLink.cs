using Warnet.Contracts;

namespace Warnet.Agent.UI;

// How the lock screen talks to the server. Two ways:
//   AgentClient = straight to the server with SignalR (dev mode on the laptop: --pc 3)
//   PipeLink    = through the Windows Service on this PC (kiosk mode: --kiosk)
// Events are raised on the UI thread.
public interface IAgentLink : IAsyncDisposable
{
    int PcNumber { get; }
    bool Connected { get; }
    PcStateDto? State { get; }

    event Action<bool>? ConnectionChanged;
    event Action<PcStateDto>? StateChanged;
    event Action<int>? Warning;
    event Action<PurchaseCompletedDto>? PurchaseCompleted;
    event Action<string>? PurchaseFailed;
    event Action<AgentCommand>? CommandReceived;   // Alur 6: restart / shut down (the screen shows it)
    event Action<PairingInfo?>? PairingChanged;    // Alur 11: "PC BELUM TERDAFTAR" + code (null = registered)

    void Start();
    Task<LoginResult> LoginTicketAsync(string code, string pin);
    Task<List<HourPrice>> GetPricesAsync();
    Task<QuoteDto> QuoteAsync(int hours);
    Task<PurchaseResult> RequestPurchaseAsync(int hours, PayMethod method);
    Task CancelPurchaseAsync();
    Task LogoutAsync();
    Task SimulateQrisPaidAsync();

    // Alur 4: members
    Task<LoginResult> LoginMemberAsync(string username, string password);
    Task<LoginResult> ChangeMemberPasswordAsync(string password, string repeat);
    Task<LoginResult> StartMemberSessionAsync();
    Task LeaveMemberHomeAsync();
    Task<List<HourPrice>> GetRegisterPricesAsync();
    Task<PurchaseResult> RequestRegisterAsync(RegisterRequest request);

    // Alur 6: apps with a window on this PC, for "Blokir" in the operator panel (kiosk mode only).
    Task ReportAppsAsync(List<string> exeNames);

    // Alur 8: food (QRIS only). ServerUrl = where the product photos are ("/photos/...").
    string ServerUrl { get; }
    Task<FoodMenuDto> GetFoodMenuAsync();
    Task<FoodOrderResult> OrderFoodAsync(FoodOrderRequest request);
    Task CancelFoodAsync();
    Task SimulateFoodPaidAsync();
}
