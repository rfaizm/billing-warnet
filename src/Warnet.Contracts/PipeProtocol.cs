using System.Text.Json;

namespace Warnet.Contracts;

// Messages on the named pipe \\.\pipe\warnet-agent between the Windows Service and the lock screen (TD-04).
// One JSON message per line.
//   UI -> service:  Kind "call"   (Id, Method, Args)      e.g. Method "LoginTicket"
//   service -> UI:  Kind "result" (Id, Result or Error)   answer to a call
//   service -> UI:  Kind "event"  (Method, Args)          e.g. "PcState", "ShowWarning"
//   service -> UI:  Kind "connection" (Connected)         server reachable or not
public sealed record PipeMessage(
    string Kind,
    int Id = 0,
    string? Method = null,
    JsonElement[]? Args = null,
    JsonElement? Result = null,
    string? Error = null,
    bool Connected = false);

public static class PipeProtocol
{
    public const string PipeName = "warnet-agent";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task WriteAsync(StreamWriter writer, PipeMessage message, CancellationToken ct = default)
    {
        await writer.WriteLineAsync(JsonSerializer.Serialize(message, Json).AsMemory(), ct);
        await writer.FlushAsync(ct);
    }

    // Returns null when the other side closed the pipe.
    public static async Task<PipeMessage?> ReadAsync(StreamReader reader, CancellationToken ct = default)
    {
        var line = await reader.ReadLineAsync(ct);
        return line is null ? null : JsonSerializer.Deserialize<PipeMessage>(line, Json);
    }

    public static JsonElement ToJson<T>(T value) => JsonSerializer.SerializeToElement(value, Json);
    public static T? FromJson<T>(JsonElement? element) => element is { } e ? e.Deserialize<T>(Json) : default;
}
