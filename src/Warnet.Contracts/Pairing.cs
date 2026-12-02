namespace Warnet.Contracts;

/// <summary>Body of POST /api/pairing/request. The agent makes up the 6-digit code and shows it on screen.</summary>
public sealed record PairingRequestBody(string Code, string MachineName, string MacAddress);

/// <summary>Answer of GET /api/pairing/status?code=... — see <see cref="PairingStatus"/>.</summary>
public sealed record PairingStatusResponse(string Status, string? Token);

public static class PairingStatus
{
    /// <summary>The operator has not typed the code yet. Ask again in a few seconds.</summary>
    public const string Waiting = "waiting";

    /// <summary>Approved. <see cref="PairingStatusResponse.Token"/> is filled, and is given only this once.</summary>
    public const string Paired = "paired";

    /// <summary>The server does not know this code (expired, server restarted, or token already taken). Make a new code.</summary>
    public const string Unknown = "unknown";
}
