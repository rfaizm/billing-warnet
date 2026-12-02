using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;

namespace Warnet.Server.Tests;

/// <summary>Starts the real server (on a free port, with a temporary database) and calls it over HTTP.</summary>
public sealed class WarnetServerTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"warnet-test-{Guid.NewGuid()}.db");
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
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools(); // releases the file so it can be deleted
        foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(_dbPath) + "*"))
            File.Delete(file);
    }

    [Fact]
    public async Task Health_returns_ok()
    {
        using var http = new HttpClient();

        var response = await http.GetAsync($"{_baseUrl}/api/health");

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>();
        Assert.Equal("ok", body!["status"]);
    }

    [Fact]
    public async Task Agent_can_connect_to_the_hub()
    {
        await using var connection = new HubConnectionBuilder().WithUrl($"{_baseUrl}/hubs/agent").Build();

        await connection.StartAsync();

        Assert.Equal(HubConnectionState.Connected, connection.State);
    }

    [Fact]
    public void Database_is_created_on_start()
    {
        Assert.True(File.Exists(_dbPath));
    }
}
