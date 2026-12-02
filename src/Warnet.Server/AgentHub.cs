using Microsoft.AspNetCore.SignalR;
using Warnet.Contracts;
using Warnet.Core;

namespace Warnet.Server;

/// <summary>
/// Live connection to every customer PC (TRD section 8). Agents connect to /hubs/agent.
/// Only paired PCs get here: WarnetServer.CheckAgentToken already checked the token.
/// </summary>
public sealed class AgentHub(PcPresence presence) : Hub
{
    private int PcId => (int)Context.GetHttpContext()!.Items[WarnetServer.PcIdKey]!;

    public override Task OnConnectedAsync()
    {
        presence.MarkSeen(PcId);
        return base.OnConnectedAsync();
    }

    /// <summary>Agent calls this every 5 seconds.</summary>
    public void Heartbeat(HeartbeatMessage message) => presence.MarkSeen(PcId);
}
