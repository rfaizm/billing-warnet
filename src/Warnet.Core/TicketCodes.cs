using System.Security.Cryptography;

namespace Warnet.Core;

// Makes the login code and PIN of a guest ticket, and the code of a cash order.
public static class TicketCodes
{
    // 6-digit code, e.g. "048213". isTaken says if a still-valid ticket already uses it.
    // random is only passed in by tests; normally a secure random number is used.
    public static string NewCode(Func<string, bool> isTaken, Func<int>? random = null) =>
        NewUnique(6, isTaken, random);

    // 4-digit code of a cash order from a PC, e.g. "4821".
    public static string NewOrderCode(Func<string, bool> isTaken, Func<int>? random = null) =>
        NewUnique(4, isTaken, random);

    // 4-digit PIN, e.g. "0715". Shown/printed once, then only its hash is kept.
    public static string NewPin() => RandomNumberGenerator.GetInt32(0, 10_000).ToString("D4");

    private static string NewUnique(int digits, Func<string, bool> isTaken, Func<int>? random)
    {
        var max = (int)Math.Pow(10, digits);
        random ??= () => RandomNumberGenerator.GetInt32(0, max);
        for (var i = 0; i < 1000; i++)
        {
            var code = random().ToString("D" + digits);
            if (!isTaken(code)) return code;
        }
        throw new InvalidOperationException("No free code found.");
    }
}
