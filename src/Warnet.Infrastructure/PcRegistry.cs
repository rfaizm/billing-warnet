using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Warnet.Contracts;
using Warnet.Core;

namespace Warnet.Infrastructure;

public enum PairingRequestResult { Ok, InvalidInput, CodeInUse, TooMany }

public enum ApproveResult { Ok, UnknownCode, NumberTaken, InvalidNumber }

/// <summary>
/// Pairing of customer PCs (TRD section 7.1) and the list of paired PCs.
/// Waiting codes are kept in memory only: they live 10 minutes, and this way the
/// plain token is never written to disk. After a restart the agent just makes a new code.
/// </summary>
public sealed class PcRegistry(IDbContextFactory<WarnetDbContext> dbFactory, TimeProvider clock)
{
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(10);

    // Anyone on the LAN can ask to pair, so limit how many waiting codes we keep.
    private const int MaxWaiting = 100;

    private sealed class Waiting(string machineName, string macAddress, DateTimeOffset expiresAt)
    {
        public string MachineName { get; } = machineName;
        public string MacAddress { get; } = macAddress;
        public DateTimeOffset ExpiresAt { get; } = expiresAt;

        /// <summary>Filled when the operator approves. Removed as soon as the agent picks it up.</summary>
        public string? Token { get; set; }
    }

    private readonly Dictionary<string, Waiting> _waiting = new(); // key = 6-digit code
    private readonly Lock _lock = new();

    /// <summary>Step 2: an agent asks to be paired with the code it shows on screen.</summary>
    public PairingRequestResult RequestPairing(string code, string machineName, string macAddress)
    {
        machineName = machineName.Trim();
        macAddress = macAddress.Trim();
        if (!IsSixDigits(code) || machineName.Length is 0 or > 100 || macAddress.Length > 50)
            return PairingRequestResult.InvalidInput;

        lock (_lock)
        {
            RemoveExpired();
            if (_waiting.TryGetValue(code, out var existing))
                // Same PC asking again is fine. Another PC with the same code must pick a new one.
                return existing.MachineName == machineName ? PairingRequestResult.Ok : PairingRequestResult.CodeInUse;

            if (_waiting.Count >= MaxWaiting)
                return PairingRequestResult.TooMany;

            _waiting[code] = new Waiting(machineName, macAddress, clock.GetUtcNow() + CodeLifetime);
            return PairingRequestResult.Ok;
        }
    }

    /// <summary>Step 5: the agent asks "am I approved?". The token is given out only once.</summary>
    public PairingStatusResponse CheckPairing(string code)
    {
        lock (_lock)
        {
            RemoveExpired();
            if (!_waiting.TryGetValue(code, out var waiting))
                return new PairingStatusResponse(PairingStatus.Unknown, null);
            if (waiting.Token is null)
                return new PairingStatusResponse(PairingStatus.Waiting, null);

            _waiting.Remove(code);
            return new PairingStatusResponse(PairingStatus.Paired, waiting.Token);
        }
    }

    /// <summary>Steps 3–4: the operator types the code and picks a PC number.</summary>
    public async Task<ApproveResult> ApproveAsync(string code, int number)
    {
        if (number is < 1 or > 999)
            return ApproveResult.InvalidNumber;

        Waiting? waiting;
        lock (_lock)
        {
            RemoveExpired();
            if (!_waiting.TryGetValue(code.Trim(), out waiting) || waiting.Token is not null)
                return ApproveResult.UnknownCode;
        }

        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.Pcs.AnyAsync(p => p.Number == number))
            return ApproveResult.NumberTaken;

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        db.Pcs.Add(new Pc(number, waiting.MachineName, waiting.MacAddress, HashToken(token)));
        await db.SaveChangesAsync();

        lock (_lock) waiting.Token = token;
        return ApproveResult.Ok;
    }

    /// <summary>Step 7: which PC owns this token? Null = unknown token.</summary>
    public async Task<int?> FindPcIdByTokenAsync(string token)
    {
        var hash = HashToken(token);
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Pcs.Where(p => p.TokenHash == hash).Select(p => (int?)p.Id).FirstOrDefaultAsync();
    }

    public async Task<List<Pc>> ListAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Pcs.OrderBy(p => p.Number).ToListAsync();
    }

    /// <summary>Suggestion for the "Nomor PC" field: highest number + 1.</summary>
    public async Task<int> NextFreeNumberAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return (await db.Pcs.MaxAsync(p => (int?)p.Number) ?? 0) + 1;
    }

    public static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static bool IsSixDigits(string code) => code.Length == 6 && code.All(char.IsAsciiDigit);

    private void RemoveExpired()
    {
        var now = clock.GetUtcNow();
        foreach (var code in _waiting.Where(w => w.Value.ExpiresAt <= now).Select(w => w.Key).ToList())
            _waiting.Remove(code);
    }
}
