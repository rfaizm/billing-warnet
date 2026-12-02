using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Warnet.Core;

namespace Warnet.Infrastructure;

/// <summary>The SQLite database (TRD section 10). More tables are added in later milestones.</summary>
public sealed class WarnetDbContext(DbContextOptions<WarnetDbContext> options) : DbContext(options)
{
    public DbSet<OperatorAccount> Operators => Set<OperatorAccount>();
    public DbSet<Pc> Pcs => Set<Pc>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<OperatorAccount>(e =>
        {
            e.ToTable("Operators");
            e.HasIndex(o => o.Username).IsUnique();
            e.Property(o => o.Name).HasMaxLength(100);
            e.Property(o => o.Username).HasMaxLength(50);
            e.Property(o => o.Role).HasConversion<string>().HasMaxLength(20);
        });

        model.Entity<Pc>(e =>
        {
            e.ToTable("Pc");
            e.HasIndex(p => p.Number).IsUnique();
            e.HasIndex(p => p.TokenHash).IsUnique();
            e.Property(p => p.MachineName).HasMaxLength(100);
            e.Property(p => p.MacAddress).HasMaxLength(50);
            e.Property(p => p.TokenHash).HasMaxLength(64);
        });
    }
}

/// <summary>Only used by "dotnet ef migrations add". The real app picks the file path at startup.</summary>
public sealed class WarnetDbContextDesignFactory : IDesignTimeDbContextFactory<WarnetDbContext>
{
    public WarnetDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<WarnetDbContext>().UseSqlite("Data Source=design.db").Options);
}
