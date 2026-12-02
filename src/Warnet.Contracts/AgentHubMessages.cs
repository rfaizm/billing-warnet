namespace Warnet.Contracts;

/// <summary>Address of the SignalR hub and the names of its methods (TRD section 8).</summary>
public static class AgentHubNames
{
    public const string Path = "/hubs/agent";

    /// <summary>Agent -> server, every 5 seconds.</summary>
    public const string Heartbeat = "Heartbeat";
}

/// <summary>
/// Sent every 5 seconds. The server already knows which PC is calling from its token,
/// so the PC id is not sent (a PC must not be able to pretend to be another PC).
/// </summary>
public sealed record HeartbeatMessage(bool UiAlive, string AgentVersion);
