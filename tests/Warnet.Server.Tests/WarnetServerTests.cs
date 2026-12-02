using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Warnet.Contracts;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server.Tests;

/// <summary>Starts the real server (on a free port, with a temporary database) and calls it over HTTP.</summary>
public sealed class WarnetServerTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"warnet-test-{Guid.NewGuid()}.db");
    private readonly HttpClient _http = new();
    private WebApplication _app = null!;
    private string _baseUrl = "";

    public async Task InitializeAsync()
    {
        // Port 0 = let Windows pick a free port, so tests never clash with a running operator app.
        _app = WarnetServer.CreateBuilder(_dbPath, "http://127.0.0.1:0").Build();
        WarnetServer.Setup(_app);
        await _app.StartAsync();
        _baseUrl = _app.Urls.First();
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools(); // releases the file so it can be deleted
        foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(_dbPath) + "*"))
            File.Delete(file);
    }

    private HubConnection Hub(string? token) => new HubConnectionBuilder()
        .WithUrl($"{_baseUrl}{AgentHubNames.Path}", o => o.AccessTokenProvider = () => Task.FromResult(token))
        .Build();

    [Fact]
    public async Task Health_returns_ok()
    {
        var response = await _http.GetAsync($"{_baseUrl}/api/health");

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.Equal("ok", body!["status"]);
    }

    [Fact]
    public void Database_is_created_on_start()
    {
        Assert.True(File.Exists(_dbPath));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Hub_refuses_pc_without_valid_token(string? token)
    {
        await using var connection = Hub(token);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => connection.StartAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
    }

    [Fact]
    public async Task Bad_pairing_request_is_rejected()
    {
        var response = await _http.PostAsJsonAsync($"{_baseUrl}/api/pairing/request",
            new PairingRequestBody("12", "PC-A", "AA"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Full_pairing_flow_then_heartbeat_makes_pc_online()
    {
        // Agent asks to pair.
        var request = await _http.PostAsJsonAsync($"{_baseUrl}/api/pairing/request",
            new PairingRequestBody("482913", "PC-TEST", "AA-BB-CC"));
        request.EnsureSuccessStatusCode();

        var waiting = await _http.GetFromJsonAsync<PairingStatusResponse>($"{_baseUrl}/api/pairing/status?code=482913");
        Assert.Equal(PairingStatus.Waiting, waiting!.Status);

        // Operator types the code on the dashboard.
        Assert.Equal(ApproveResult.Ok, await _app.Services.GetRequiredService<PcRegistry>().ApproveAsync("482913", 3));

        // Agent picks up its token.
        var paired = await _http.GetFromJsonAsync<PairingStatusResponse>($"{_baseUrl}/api/pairing/status?code=482913");
        Assert.Equal(PairingStatus.Paired, paired!.Status);

        // Agent connects with the token and sends a heartbeat.
        await using var connection = Hub(paired.Token);
        await connection.StartAsync();
        await connection.InvokeAsync(AgentHubNames.Heartbeat, new HeartbeatMessage(true, "test"));

        var pc = Assert.Single(await _app.Services.GetRequiredService<PcRegistry>().ListAsync());
        Assert.Equal(3, pc.Number);
        Assert.True(_app.Services.GetRequiredService<PcPresence>().IsOnline(pc.Id));
    }
}
