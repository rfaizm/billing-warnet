using Microsoft.AspNetCore.SignalR;

namespace Warnet.Server;

/// <summary>
/// Live connection to every customer PC (TRD section 8). Agents connect to /hubs/agent.
/// Methods like Heartbeat are added together with pairing (M2 part 4).
/// </summary>
public sealed class AgentHub : Hub
{
}
