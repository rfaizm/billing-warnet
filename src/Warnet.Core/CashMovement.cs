namespace Warnet.Core;

// Cash the owner takes out of the drawer (Withdraw = Tarik Kas)
// or puts into the drawer (TopUp = Tambah Kas). This is NOT income.
public enum CashMovementType
{
    Withdraw,
    TopUp
}

// One cash movement. Voided = cancelled, so it does not count anymore.
public sealed record CashMovement(CashMovementType Type, long Amount, bool Voided = false);
