using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Warnet.Core;
using Warnet.Infrastructure;
using Warnet.Server;

namespace Warnet.Server.Tests;

// A fresh SQLite database in memory for each test, with Budi and Andi (password 1234).
public sealed class TestDb : IDisposable
{
    private readonly SqliteConnection _conn = new("Data Source=:memory:");
    private readonly ServiceProvider _sp;

    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero));
    public IDbContextFactory<WarnetDbContext> Factory { get; }
    public OperatorService Operators { get; }
    public ShiftService Shifts { get; }

    public TestDb()
    {
        _conn.Open(); // the in-memory database lives as long as this connection is open
        _sp = new ServiceCollection().AddDbContextFactory<WarnetDbContext>(o => o.UseSqlite(_conn)).BuildServiceProvider();
        Factory = _sp.GetRequiredService<IDbContextFactory<WarnetDbContext>>();
        using (var db = Factory.CreateDbContext()) db.Database.Migrate();
        DevSeed.AddDemoOperators(Factory);
        Operators = new OperatorService(Factory, Time);
        Shifts = new ShiftService(Factory, Time);
    }

    public WarnetDbContext Db() => Factory.CreateDbContext();

    public int IdOf(string username)
    {
        using var db = Db();
        return db.Operators.Single(o => o.Username == username).Id;
    }

    public void Dispose()
    {
        _sp.Dispose();
        _conn.Dispose();
    }
}
