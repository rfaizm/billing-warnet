namespace Warnet.Core;

// One line in the audit log: who did what, and when.
// Append-only: a line is never changed or deleted (Infrastructure blocks it).
public sealed class AuditLog
{
    public long Id { get; private set; }
    public DateTime AtUtc { get; private set; }
    public int? OperatorId { get; private set; }  // null = nobody logged in (e.g. unknown username)
    public string Action { get; private set; } = "";
    public string? Detail { get; private set; }

    private AuditLog() { } // for EF Core

    public AuditLog(DateTime atUtc, int? operatorId, string action, string? detail = null)
    {
        AtUtc = atUtc;
        OperatorId = operatorId;
        Action = action;
        Detail = detail;
    }
}

// Names of audit actions, so we do not mistype them.
public static class AuditActions
{
    public const string LoginOk = "LoginOk";
    public const string LoginFailed = "LoginFailed";
    public const string ShiftOpened = "ShiftOpened";
    public const string OpeningCashDiffers = "OpeningCashDiffers";
    public const string Locked = "Locked";
    public const string Unlocked = "Unlocked";
    public const string UnlockFailed = "UnlockFailed";
    public const string AppClosed = "AppClosed";
    public const string Sale = "Sale";
    public const string PaymentNotPaid = "PaymentNotPaid";
    public const string SessionStarted = "SessionStarted";
    public const string SessionEnded = "SessionEnded";
    public const string TicketReprinted = "TicketReprinted";
    public const string TicketLoginOk = "TicketLoginOk";
    public const string TicketLoginFailed = "TicketLoginFailed";
    public const string PcLogout = "PcLogout";
    public const string OrderCreated = "OrderCreated";
    public const string OrderAccepted = "OrderAccepted";
    public const string OrderRejected = "OrderRejected";
    public const string OrderExpired = "OrderExpired";
    public const string OrderCancelled = "OrderCancelled";
    public const string MemberLoginOk = "MemberLoginOk";
    public const string MemberLoginFailed = "MemberLoginFailed";
    public const string MemberCreated = "MemberCreated";
    public const string MemberPasswordChanged = "MemberPasswordChanged";
    public const string MemberPasswordReset = "MemberPasswordReset";
    public const string BatchExpired = "BatchExpired";
    public const string SettingChanged = "SettingChanged";
    public const string OwnerPinOk = "OwnerPinOk";
    public const string OwnerPinFailed = "OwnerPinFailed";
    public const string LedgerVoided = "LedgerVoided";
    public const string ShiftClosed = "ShiftClosed";
    public const string PcControl = "PcControl";
    public const string CashMoved = "CashMoved";            // Alur 7: Tarik / Tambah Kas
    public const string CashMoveVoided = "CashMoveVoided";
    public const string OwnerPinChanged = "OwnerPinChanged";
    public const string CountLocked = "CountLocked";
    public const string FoodPaid = "FoodPaid";              // Alur 8
    public const string FoodStatus = "FoodStatus";
    public const string FoodNotServed = "FoodNotServed";
    public const string StockChanged = "StockChanged";
    public const string ProductChanged = "ProductChanged";   // Alur 6: Detail = "PC 07: Kunci ..."
    public const string Connection = "Connection";            // Alur 10: PC disconnected / back / session ended at the limit
    public const string ReplacementTicket = "ReplacementTicket"; // Alur 10: "Jadikan tiket" (Rp0, not a sale)
    public const string AppStarted = "AppStarted";            // Alur 10: after closed / crash
    public const string PcPaired = "PcPaired";                // Alur 11: PC didaftarkan / diganti / dilepas / kelas
    public const string SetupDone = "SetupDone";              // Alur 11: first setup finished
    public const string Backup = "Backup";                    // Alur 11: backup made / failed / restored
    public const string OperatorChanged = "OperatorChanged";  // Alur 11: added / password / (de)activated (never the password)
    public const string Pindahan = "Pindahan";                // Alur 12: carried-over package added / voided / Excel upload
    public const string OldIncome = "OldIncome";              // Alur 12: Detail = "2026-11 Billing: Rp0 -> Rp15.000.000"
    public const string Queue = "Queue";                      // Alur 9: Detail = "Rizal (VIP): dipanggil, PC 22"
}
