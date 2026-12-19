using System.Security.Cryptography;

namespace Warnet.Core;

// Makes the login code and PIN of a guest ticket.
public static class TicketCodes
{
    // 6-digit code, e.g. "048213". isTaken says if a still-valid ticket already uses it.
    // random is only passed in by tests; normally a secure random number is used.
    public static string NewCode(Func<string, bool> isTaken, Func<int>? random = null)
    {
        random ??= () => RandomNumberGenerator.GetInt32(0, 1_000_000);
        for (var i = 0; i < 1000; i++)
        {
            var code = random().ToString("D6");
            if (!isTaken(code)) return code;
        }
        throw new InvalidOperationException("No free ticket code found.");
    }

    // 4-digit PIN, e.g. "0715". Shown/printed once, then only its hash is kept.
    public static string NewPin() => RandomNumberGenerator.GetInt32(0, 10_000).ToString("D4");
}
