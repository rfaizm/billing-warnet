namespace Warnet.Contracts;

// Messages between a customer PC (agent) and the server (inside the operator app).
// The SERVER owns the time: the PC only shows what the server sends.

// ---- PC -> server (hub methods on /hubs/agent) ----
//   Hello(AgentHello)                 -> HelloResult     first call after connecting
//   Heartbeat()                                          every 5 s
//   LoginTicket(TicketLogin)          -> LoginResult
//   GetPrices()                       -> List<HourPrice> quick buttons of the hour picker
//   Quote(int hours)                  -> QuoteDto
//   RequestPurchase(PurchaseRequest)  -> PurchaseResult  QRIS or cash pending order
//   CancelPurchase()                                     close QR / cancel the cash order
//   SimulateQrisPaid()                                   DEBUG only
//   Logout()
//   Alur 4 (member):
//   LoginMember(MemberLogin)          -> LoginResult     then the PC shows the saldo screen (PcScreen.MemberHome)
//   ChangeMemberPassword(ChangePasswordRequest) -> LoginResult   when MustChangePassword
//   StartMemberSession()              -> LoginResult     "MULAI MAIN"
//   LeaveMemberHome()                                    "Keluar" on the saldo screen
//   GetRegisterPrices()               -> List<HourPrice> 10 h and 100 h of this PC's class
//   RequestRegister(RegisterRequest)  -> PurchaseResult  account is made ONLY after payment
//   Alur 6 (kendali PC):
//   ReportApps(List<string>)                             apps running on the PC ("chrome.exe"), every 5 s
//   Alur 8 (pesan makanan, QRIS only):
//   GetFoodMenu()                     -> FoodMenuDto     menu + why ordering is off (no cost prices!)
//   OrderFood(FoodOrderRequest)       -> FoodOrderResult QRIS for the food; the server decides price, stock and PC
//   CancelFood()                                         close the food QR
//   SimulateFoodPaid()                                   DEBUG only

// ---- server -> PC (IAgentClient) ----
//   PcState(PcStateDto)     every second and on change (covers SessionStarted / SessionTick / LockForGrace / SessionEnded)
//   ShowWarning(int)        10 / 5 / 1 minutes left
//   PurchaseCompleted(...)  paid: hours added
//   PurchaseFailed(string)  QRIS expired / cancelled, order rejected / expired
//   Command(AgentCommand)   Alur 6: restart / shut down this PC
//   Blocklist(List<string>) Alur 6: apps to close on this PC, now and whenever they start again

public interface IAgentClient
{
    Task PcState(PcStateDto state);
    Task ShowWarning(int minutesLeft);
    Task PurchaseCompleted(PurchaseCompletedDto info);
    Task PurchaseFailed(string reason);
    Task Command(AgentCommand command);
    Task Blocklist(List<string> exeNames);
}

// Unpaired (Alur 11): the operator released this PC ("Lepas") or gave its number to another computer: forget the key.
public enum AgentCommand { Restart, Shutdown, Unpaired }

// DEV ONLY: PC number + a dev token. Real pairing with a 6-digit code comes in Alur 11.
// Mac = wired adapter of the PC (Alur 6d "Nyalakan PC"); null when unknown.
// Alur 11: a paired PC sends its Token (from pairing); PcNumber / DevToken are only used by the Debug dev mode.
public sealed record AgentHello(int PcNumber, string DevToken, string? Mac = null, string? Token = null, string? Version = null);   // Version: AppVersion.Text

// Alur 11 pairing (REST, before the hub): POST /api/pairing/request, then GET /api/pairing/status?code=…
public sealed record PairingRequest(string Code, string MachineName);
public sealed record PairingStatus(string Status, string? Token = null, int? PcNumber = null)   // "waiting" / "paired" / "expired" / "unknown"
{
    public const string Waiting = "waiting", Paired = "paired", Expired = "expired", Unknown = "unknown";
}
public sealed record HelloResult(bool Ok, string? Error, PcStateDto? State, List<string>? Blocklist = null);

// Paused = "PC DIKUNCI OPERATOR" (clock stopped). Checking = "PC SEDANG DICEK" (login refused).
// Held = Alur 9 "PC INI SEDANG DITAHAN" for someone in the queue (login and registration refused). New values go at the end.
public enum PcScreen { Locked, Playing, Grace, MemberHome, Paused, Checking, Held }

public sealed record PcStateDto(
    int PcNumber,
    string ClassName,
    PcScreen Screen,
    long SecondsLeft,
    int GraceSecondsLeft,
    bool GracePaused,            // waiting for a payment: grace countdown stops
    string? TicketCode,          // null = operator-started session (no ticket)
    DateTime? TicketValidUntilUtc,
    PendingOrderDto? PendingOrder,
    QrisDto? OpenQris,
    MemberHomeDto? Member = null,   // saldo screen, or the member who is playing
    bool MemberFeature = true,      // false: hide everything about members
    string? Promo = null,
    QrisDto? FoodQris = null,          // Alur 8: open food QR on this PC
    FoodStatusDto? Food = null,        // Alur 8: latest food order of this PC (widget status)
    string? Notice = null,             // Alur 10: short message ("Tersambung lagi…") or the lock screen note after a long disconnect
    bool QrisOff = false,              // Alur 10: internet down / no keys: QRIS buttons off ("QRIS tidak tersedia. Pakai tunai.")
    string? BannerImage = null);       // Alur 11: banner picture on the lock screen ("/banner/<file>"); its text comes in Promo

// Alur 8: food on the customer PC. Photo = "/photos/<file>.jpg" on the server (null = placeholder).
public sealed record FoodMenuItemDto(int ProductId, string Name, string Category, long Price, int Available, bool Low, string? PhotoUrl);
public sealed record FoodMenuDto(bool Enabled, string? Reason, List<FoodMenuItemDto> Items);
public sealed record FoodCartLineDto(int ProductId, int Qty);
public sealed record FoodOrderRequest(List<FoodCartLineDto> Items, string? Note);
public sealed record FoodOrderResult(bool Ok, string? Error, QrisDto? Qris);
public sealed record FoodStatusDto(string No, string Status, string Items, bool Done);

// Member on this PC: name, balance of this PC's class, active packages (soonest expiry first).
public sealed record MemberHomeDto(
    string Username, bool MustChangePassword, string ClassName, long ClassMinutes,
    List<MemberBatchDto> Batches, List<ClassBalanceDto> OtherClasses, bool FirstLogin = false);   // FirstLogin: Data Awal account, never used (Alur 12)
public sealed record MemberBatchDto(string PackageName, long MinutesLeft, DateTime ExpiresAtUtc, bool UsedFirst);
public sealed record ClassBalanceDto(string ClassName, long Minutes);

public sealed record MemberLogin(string Username, string Password);
public sealed record ChangePasswordRequest(string Password, string Repeat);
public sealed record RegisterRequest(string Username, string Password, string Repeat, int Hours, PayMethod Method);

public sealed record PendingOrderDto(string Code, int Hours, long Amount, DateTime ExpiresAtUtc);
public sealed record QrisDto(int PaymentId, string QrString, long Amount, DateTime ExpiresAtUtc);

public sealed record TicketLogin(string Code, string Pin);
public sealed record LoginResult(bool Ok, string? Error);

public sealed record HourPrice(int Hours, long Price, bool IsPackage, string? Validity = null);   // Validity: "48 jam" / "30 hari" from Pengaturan → Harga
public sealed record QuoteDto(int Hours, long Price, string Breakdown, DateTime ExpiresAtUtc, bool EndsToday, int? HintHours, long? HintPrice);

public enum PayMethod { Qris, Cash }
public sealed record PurchaseRequest(int Hours, PayMethod Method);
public sealed record PurchaseResult(bool Ok, string? Error, PendingOrderDto? Order, QrisDto? Qris);

public sealed record PurchaseCompletedDto(int Hours, long Amount, string? Message = null);
