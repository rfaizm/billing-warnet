namespace Warnet.Core;

// What happens after an operator types a correct password.
public enum AfterLogin
{
    OpenNewShift,         // no shift is open -> show "Buka Shift"
    ContinueShift,        // this operator's own shift is open -> go to Dashboard
    BlockedByOtherShift   // another operator's shift is open -> not allowed in
}

public static class ShiftRules
{
    // Only ONE shift can be open. Only its owner may continue it.
    public static AfterLogin Decide(Shift? openShift, int operatorId) =>
        openShift is null ? AfterLogin.OpenNewShift
        : openShift.OperatorId == operatorId ? AfterLogin.ContinueShift
        : AfterLogin.BlockedByOtherShift;
}
