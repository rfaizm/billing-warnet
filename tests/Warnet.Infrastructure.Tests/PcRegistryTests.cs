using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Time.Testing;
using Warnet.Contracts;
using Warnet.Infrastructure;

namespace Warnet.Infrastructure.Tests;

public sealed class PcRegistryTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
    private readonly PcRegistry _registry;

    public PcRegistryTests()
    {
        _connection.Open();
        var options = new DbContextOptionsBuilder<WarnetDbContext>().UseSqlite(_connection).Options;
        var factory = new PooledDbContextFactory<WarnetDbContext>(options);
        using (var db = factory.CreateDbContext()) db.Database.Migrate();
        _registry = new PcRegistry(factory, _clock);
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public void New_code_is_waiting_until_operator_approves()
    {
        Assert.Equal(PairingRequestResult.Ok, _registry.RequestPairing("482913", "PC-KASIR", "AA-BB"));

        Assert.Equal(PairingStatus.Waiting, _registry.CheckPairing("482913").Status);
    }

    [Fact]
    public void Unknown_code_says_unknown()
    {
        Assert.Equal(PairingStatus.Unknown, _registry.CheckPairing("111111").Status);
    }

    [Fact]
    public async Task Approve_gives_token_only_once_and_token_finds_the_pc()
    {
        _registry.RequestPairing("482913", "PC-KASIR", "AA-BB");

        Assert.Equal(ApproveResult.Ok, await _registry.ApproveAsync("482913", 7));
        var first = _registry.CheckPairing("482913");
        var second = _registry.CheckPairing("482913");

        Assert.Equal(PairingStatus.Paired, first.Status);
        Assert.Equal(64, first.Token!.Length); // 32 random bytes as hex
        Assert.Equal(PairingStatus.Unknown, second.Status);
        Assert.Null(second.Token);

        var pc = Assert.Single(await _registry.ListAsync());
        Assert.Equal(7, pc.Number);
        Assert.Equal("PC-KASIR", pc.MachineName);
        Assert.Equal(pc.Id, await _registry.FindPcIdByTokenAsync(first.Token));
    }

    [Fact]
    public async Task Database_stores_only_the_hash_of_the_token()
    {
        _registry.RequestPairing("482913", "PC-KASIR", "AA-BB");
        await _registry.ApproveAsync("482913", 1);
        var token = _registry.CheckPairing("482913").Token!;

        var pc = Assert.Single(await _registry.ListAsync());

        Assert.NotEqual(token, pc.TokenHash);
        Assert.Equal(PcRegistry.HashToken(token), pc.TokenHash);
    }

    [Fact]
    public async Task Wrong_token_finds_nothing()
    {
        Assert.Null(await _registry.FindPcIdByTokenAsync("not-a-real-token"));
    }

    [Fact]
    public async Task Code_expires_after_10_minutes()
    {
        _registry.RequestPairing("482913", "PC-KASIR", "AA-BB");

        _clock.Advance(PcRegistry.CodeLifetime);

        Assert.Equal(PairingStatus.Unknown, _registry.CheckPairing("482913").Status);
        Assert.Equal(ApproveResult.UnknownCode, await _registry.ApproveAsync("482913", 1));
    }

    [Fact]
    public async Task Pc_number_cannot_be_used_twice()
    {
        _registry.RequestPairing("111111", "PC-A", "AA");
        _registry.RequestPairing("222222", "PC-B", "BB");
        await _registry.ApproveAsync("111111", 1);

        Assert.Equal(ApproveResult.NumberTaken, await _registry.ApproveAsync("222222", 1));
        Assert.Equal(2, await _registry.NextFreeNumberAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1000)]
    public async Task Pc_number_must_be_1_to_999(int number)
    {
        _registry.RequestPairing("111111", "PC-A", "AA");

        Assert.Equal(ApproveResult.InvalidNumber, await _registry.ApproveAsync("111111", number));
    }

    [Fact]
    public void Another_pc_cannot_take_a_code_in_use_but_same_pc_can_ask_again()
    {
        _registry.RequestPairing("482913", "PC-A", "AA");

        Assert.Equal(PairingRequestResult.CodeInUse, _registry.RequestPairing("482913", "PC-B", "BB"));
        Assert.Equal(PairingRequestResult.Ok, _registry.RequestPairing("482913", "PC-A", "AA"));
    }

    [Theory]
    [InlineData("12345", "PC-A")]
    [InlineData("1234567", "PC-A")]
    [InlineData("12a456", "PC-A")]
    [InlineData("123456", "  ")]
    public void Bad_code_or_empty_name_is_rejected(string code, string machineName)
    {
        Assert.Equal(PairingRequestResult.InvalidInput, _registry.RequestPairing(code, machineName, "AA"));
    }
}
