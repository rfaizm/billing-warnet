using Warnet.Contracts;

namespace Warnet.Server.Tests;

public class PipeProtocolTests
{
    [Fact]
    public async Task Call_and_event_survive_a_round_trip()
    {
        var stream = new MemoryStream();
        var writer = new StreamWriter(stream, leaveOpen: true);
        await PipeProtocol.WriteAsync(writer, new PipeMessage("call", 7, "LoginTicket", [PipeProtocol.ToJson(new TicketLogin("435645", "9238"))]));
        var state = new PcStateDto(3, "Regular", PcScreen.Playing, 3600, 0, false, "435645", null, null, null);
        await PipeProtocol.WriteAsync(writer, new PipeMessage("event", Method: "PcState", Args: [PipeProtocol.ToJson(state)]));

        stream.Position = 0;
        var reader = new StreamReader(stream);
        var call = await PipeProtocol.ReadAsync(reader);
        var ev = await PipeProtocol.ReadAsync(reader);

        Assert.Equal(("call", 7, "LoginTicket"), (call!.Kind, call.Id, call.Method));
        Assert.Equal(new TicketLogin("435645", "9238"), PipeProtocol.FromJson<TicketLogin>(call.Args![0]));
        Assert.Equal(state, PipeProtocol.FromJson<PcStateDto>(ev!.Args![0]));
        Assert.Null(await PipeProtocol.ReadAsync(reader)); // end of stream = pipe closed
    }

    [Fact]
    public async Task Result_with_error_is_kept()
    {
        var stream = new MemoryStream();
        var writer = new StreamWriter(stream, leaveOpen: true);
        await PipeProtocol.WriteAsync(writer, new PipeMessage("result", 3, Error: "Server tidak terhubung."));
        stream.Position = 0;

        var msg = await PipeProtocol.ReadAsync(new StreamReader(stream));
        Assert.Equal("Server tidak terhubung.", msg!.Error);
        Assert.Null(msg.Result);
    }
}
