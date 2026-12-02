using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Infrastructure.Tests;

public sealed class OperatorAccountsTests : IDisposable
{
    // An in-memory SQLite database lives as long as this connection is open.
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly OperatorAccounts _accounts;

    public OperatorAccountsTests()
    {
        _connection.Open();
        var options = new DbContextOptionsBuilder<WarnetDbContext>().UseSqlite(_connection).Options;
        var factory = new PooledDbContextFactory<WarnetDbContext>(options);
        using (var db = factory.CreateDbContext()) db.Database.Migrate();
        _accounts = new OperatorAccounts(factory);
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task New_database_has_no_operators()
    {
        Assert.False(await _accounts.AnyExistsAsync());
    }

    [Fact]
    public async Task First_operator_is_admin_and_password_is_not_stored_as_plain_text()
    {
        var account = await _accounts.CreateFirstAsync(" Budi ", " Budi ", "rahasia1");

        Assert.True(await _accounts.AnyExistsAsync());
        Assert.Equal("Budi", account.Name);
        Assert.Equal("budi", account.Username);
        Assert.Equal(OperatorRole.Admin, account.Role);
        Assert.DoesNotContain("rahasia1", account.PasswordHash);
    }

    [Fact]
    public async Task Wizard_cannot_create_a_second_operator()
    {
        await _accounts.CreateFirstAsync("Budi", "budi", "rahasia1");

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => _accounts.CreateFirstAsync("Andi", "andi", "rahasia2"));
    }

    [Theory]
    [InlineData("", "budi", "rahasia1")]
    [InlineData("Budi", "  ", "rahasia1")]
    [InlineData("Budi", "budi", "12345")]
    public async Task Create_first_rejects_bad_input(string name, string username, string password)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _accounts.CreateFirstAsync(name, username, password));
        Assert.False(await _accounts.AnyExistsAsync());
    }

    [Fact]
    public async Task Login_works_with_right_password_and_any_username_case()
    {
        await _accounts.CreateFirstAsync("Budi", "budi", "rahasia1");

        var account = await _accounts.LoginAsync("BUDI", "rahasia1");

        Assert.NotNull(account);
        Assert.Equal("Budi", account.Name);
    }

    [Theory]
    [InlineData("budi", "salah123")]
    [InlineData("andi", "rahasia1")]
    public async Task Login_fails_with_wrong_password_or_unknown_user(string username, string password)
    {
        await _accounts.CreateFirstAsync("Budi", "budi", "rahasia1");

        Assert.Null(await _accounts.LoginAsync(username, password));
    }
}
