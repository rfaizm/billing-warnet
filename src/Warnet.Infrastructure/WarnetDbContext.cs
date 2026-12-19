using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Warnet.Core;

namespace Warnet.Infrastructure;

// The database (SQLite). One DbSet = one table.
public sealed class WarnetDbContext(DbContextOptions<WarnetDbContext> options) : DbContext(options)
{
    // Default place of the database file on the operator PC.
    public static readonly string DefaultDbPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Warnet", "warnet.db");

    public DbSet<Operator> Operators => Set<Operator>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    // Every context gets the guard that keeps AuditLog append-only.
    protected override void OnConfiguring(DbContextOptionsBuilder b) => b.AddInterceptors(AppendOnlyGuard.Instance);

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<Operator>(e =>
        {
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.Username).HasMaxLength(50);
            e.Property(x => x.DisplayName).HasMaxLength(100);
        });

        m.Entity<Shift>(e =>
        {
            e.HasOne<Operator>().WithMany().HasForeignKey(x => x.OperatorId);
            e.HasIndex(x => x.ClosedAtUtc);
        });

        m.Entity<AuditLog>(e =>
        {
            e.Property(x => x.Action).HasMaxLength(50);
            e.HasIndex(x => x.AtUtc);
        });

        // SQLite loses "this is UTC" when it reads a date back. Mark all dates as UTC again.
        foreach (var p in m.Model.GetEntityTypes().SelectMany(t => t.GetProperties()))
        {
            if (p.ClrType == typeof(DateTime))
                p.SetValueConverter(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
                    v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc)));
            else if (p.ClrType == typeof(DateTime?))
                p.SetValueConverter(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime?, DateTime?>(
                    v => v, v => v == null ? null : DateTime.SpecifyKind(v.Value, DateTimeKind.Utc)));
        }
    }

    // Make the options for a SQLite file. Creates the folder if missing.
    public static DbContextOptions<WarnetDbContext> SqliteOptions(string dbPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        return new DbContextOptionsBuilder<WarnetDbContext>().UseSqlite($"Data Source={dbPath}").Options;
    }
}

// Only used by the "dotnet ef" tool when making migrations.
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<WarnetDbContext>
{
    public WarnetDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<WarnetDbContext>().UseSqlite("Data Source=design.db").Options);
}
