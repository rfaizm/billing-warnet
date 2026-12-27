using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Warnet.Contracts;

namespace Warnet.Agent.Service;

// The named pipe \\.\pipe\warnet-agent: the lock screen connects here.
// Only SYSTEM (this service) and the logged-in user may use it.
public sealed class PipeServer(ServerLink server) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var pipe = NamedPipeServerStreamAcl.Create(PipeProtocol.PipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, Security());
                await pipe.WaitForConnectionAsync(ct);
                FileLog.Write("Layar kunci tersambung ke pipe.");
                await ServeAsync(pipe, ct);
                FileLog.Write("Layar kunci lepas dari pipe.");
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                FileLog.Write($"Pipe error: {ex.Message}");
                await Task.Delay(1000, ct);
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        using var reader = new StreamReader(pipe);
        var writer = new StreamWriter(pipe);
        var gate = new SemaphoreSlim(1, 1);

        async Task SendAsync(PipeMessage m)
        {
            await gate.WaitAsync(ct);
            try { await PipeProtocol.WriteAsync(writer, m, ct); }
            catch (IOException) { /* lock screen closed */ }
            finally { gate.Release(); }
        }

        void Forward(PipeMessage m) => _ = SendAsync(m);
        server.Message += Forward;
        try
        {
            await SendAsync(new PipeMessage("connection", Connected: server.Connected));
            if (server.LastState is { } state) await SendAsync(state);
                if (server.LastPairing is { } pairing) await SendAsync(pairing);   // Alur 11: PC-11 screen

            while (await PipeProtocol.ReadAsync(reader, ct) is { } msg)
            {
                if (msg.Kind != "call") continue;
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var result = await server.CallAsync(msg.Method!, msg.Args ?? []);
                        await SendAsync(new PipeMessage("result", msg.Id, Result: result));
                    }
                    catch (Exception ex)
                    {
                        await SendAsync(new PipeMessage("result", msg.Id, Error: ex.GetBaseException().Message));
                    }
                }, ct);
            }
        }
        finally { server.Message -= Forward; }
    }

    // SYSTEM: full control. Logged-in (interactive) user: read/write.
    private static PipeSecurity Security()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null),
            PipeAccessRights.ReadWrite, AccessControlType.Allow));
        return security;
    }
}
