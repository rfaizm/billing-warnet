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

// ---- server -> PC (IAgentClient) ----
//   PcState(PcStateDto)     every second and on change (covers SessionStarted / SessionTick / LockForGrace / SessionEnded)
//   ShowWarning(int)        10 / 5 / 1 minutes left
//   PurchaseCompleted(...)  paid: hours added
//   PurchaseFailed(string)  QRIS expired / cancelled, order rejected / expired

public interface IAgentClient
{
    Task PcState(PcStateDto state);
    Task ShowWarning(int minutesLeft);
    Task PurchaseCompleted(PurchaseCompletedDto info);
    Task PurchaseFailed(string reason);
}

// DEV ONLY: PC number + a dev token. Real pairing with a 6-digit code comes in Alur 11.
public sealed record AgentHello(int PcNumber, string DevToken);
public sealed record HelloResult(bool Ok, string? Error, PcStateDto? State);

public enum PcScreen { Locked, Playing, Grace, MemberHome }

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
    string? Promo = null);

// Member on this PC: name, balance of this PC's class, active packages (soonest expiry first).
public sealed record MemberHomeDto(
    string Username, bool MustChangePassword, string ClassName, long ClassMinutes,
    List<MemberBatchDto> Batches, List<ClassBalanceDto> OtherClasses);
public sealed record MemberBatchDto(string PackageName, long MinutesLeft, DateTime ExpiresAtUtc, bool UsedFirst);
public sealed record ClassBalanceDto(string ClassName, long Minutes);

public sealed record MemberLogin(string Username, string Password);
public sealed record ChangePasswordRequest(string Password, string Repeat);
public sealed record RegisterRequest(string Username, string Password, string Repeat, int Hours, PayMethod Method);

public sealed record PendingOrderDto(string Code, int Hours, long Amount, DateTime ExpiresAtUtc);
public sealed record QrisDto(int PaymentId, string QrString, long Amount, DateTime ExpiresAtUtc);

public sealed record TicketLogin(string Code, string Pin);
public sealed record LoginResult(bool Ok, string? Error);

public sealed record HourPrice(int Hours, long Price, bool IsPackage);
public sealed record QuoteDto(int Hours, long Price, string Breakdown, DateTime ExpiresAtUtc, bool EndsToday, int? HintHours, long? HintPrice);

public enum PayMethod { Qris, Cash }
public sealed record PurchaseRequest(int Hours, PayMethod Method);
public sealed record PurchaseResult(bool Ok, string? Error, PendingOrderDto? Order, QrisDto? Qris);

public sealed record PurchaseCompletedDto(int Hours, long Amount, string? Message = null);
