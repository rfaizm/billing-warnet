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
    public DbSet<PcClass> PcClasses => Set<PcClass>();
    public DbSet<Pc> Pcs => Set<Pc>();
    public DbSet<Package> Packages => Set<Package>();
    public DbSet<GuestTicket> GuestTickets => Set<GuestTicket>();
    public DbSet<HourBatch> HourBatches => Set<HourBatch>();
    public DbSet<PcSession> Sessions => Set<PcSession>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<PendingOrder> PendingOrders => Set<PendingOrder>();
    public DbSet<Member> Members => Set<Member>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<LedgerVoid> LedgerVoids => Set<LedgerVoid>();
    public DbSet<PcActionLog> PcActionLogs => Set<PcActionLog>();
    public DbSet<BlockedApp> BlockedApps => Set<BlockedApp>();
    public DbSet<CashMove> CashMoves => Set<CashMove>();
    public DbSet<CashMoveVoid> CashMoveVoids => Set<CashMoveVoid>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<FoodOrder> FoodOrders => Set<FoodOrder>();
    public DbSet<FoodOrderItem> FoodOrderItems => Set<FoodOrderItem>();
    public DbSet<QueueEntry> QueueEntries => Set<QueueEntry>();
    public DbSet<PindahanEntry> PindahanEntries => Set<PindahanEntry>();      // Alur 12
    public DbSet<HistoricalIncome> HistoricalIncomes => Set<HistoricalIncome>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();

    // Every context gets the guard that keeps AuditLog and LedgerEntry append-only.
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

        m.Entity<PcClass>(e => e.Property(x => x.Name).HasMaxLength(30));
        m.Entity<Pc>(e =>
        {
            e.HasIndex(x => x.Number).IsUnique();
            e.HasOne<PcClass>().WithMany().HasForeignKey(x => x.PcClassId);
            e.Property(x => x.LockNotice).HasMaxLength(200);
            e.Property(x => x.Registered).HasDefaultValue(true);   // existing PCs stay in use
            e.Property(x => x.MachineName).HasMaxLength(64);
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.HasIndex(x => x.TokenHash).IsUnique().HasFilter("\"TokenHash\" IS NOT NULL");
        });
        m.Entity<Package>(e => e.HasOne<PcClass>().WithMany().HasForeignKey(x => x.PcClassId));
        m.Entity<GuestTicket>(e =>
        {
            e.HasIndex(x => x.Code);
            e.Property(x => x.Code).HasMaxLength(6);
        });
        m.Entity<HourBatch>(e =>
        {
            e.HasIndex(x => x.TicketId);
            e.HasIndex(x => x.SessionId);
            e.HasIndex(x => x.ExpiresAtUtc);
            e.HasIndex(x => x.MemberId);
        });
        m.Entity<PcSession>(e =>
        {
            e.HasIndex(x => new { x.PcId, x.State });
            // One running session per member, enforced by the database too (two PCs at the same moment).
            e.HasIndex(x => x.MemberId).IsUnique()
                .HasFilter($"\"MemberId\" IS NOT NULL AND \"State\" <> {(int)SessionState.Ended}");
        });
        m.Entity<Member>(e =>
        {
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.Username).HasMaxLength(40);   // 20 typed + "#batalN" after a Data Awal void
            e.Property(x => x.FullName).HasMaxLength(40);
            e.Property(x => x.Phone).HasMaxLength(20);
        });
        // Alur 12 Data Awal.
        m.Entity<PindahanEntry>(e =>
        {
            e.HasOne<Member>().WithMany().HasForeignKey(x => x.MemberId);
            e.HasOne<HourBatch>().WithMany().HasForeignKey(x => x.HourBatchId);
            e.HasIndex(x => x.MemberId);
            e.HasIndex(x => x.CreatedAtUtc);
            e.Property(x => x.CustomerName).HasMaxLength(40);
            e.Property(x => x.Username).HasMaxLength(20);
            e.Property(x => x.Phone).HasMaxLength(20);
            e.Property(x => x.ExpiryProof).HasMaxLength(200);
            e.Property(x => x.VoidReason).HasMaxLength(200);
        });
        m.Entity<HistoricalIncome>(e =>
        {
            e.HasIndex(x => new { x.Month, x.Source }).IsUnique();
            e.Property(x => x.Month).HasMaxLength(7);
            e.Property(x => x.Note).HasMaxLength(200);
        });
        m.Entity<ImportBatch>(e => e.Property(x => x.FileName).HasMaxLength(120));
        m.Entity<Setting>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(50);
        });
        m.Entity<Payment>(e =>
        {
            e.HasIndex(x => x.OrderId).IsUnique();
            e.HasIndex(x => x.ShiftId);
            e.HasIndex(x => new { x.Status, x.PcId });   // open (Pending) payments: checked every second
        });
        m.Entity<LedgerEntry>(e => e.HasIndex(x => x.ShiftId));
        m.Entity<LedgerVoid>(e => e.HasIndex(x => x.LedgerEntryId).IsUnique()); // a line can be cancelled only once
        m.Entity<PcActionLog>(e =>
        {
            e.HasIndex(x => new { x.PcId, x.AtUtc });
            e.Property(x => x.Action).HasMaxLength(50);
        });
        m.Entity<CashMove>(e =>
        {
            e.HasIndex(x => x.ShiftId);
            e.HasIndex(x => x.RequestId).IsUnique();   // a double click cannot save twice
            e.Property(x => x.Reason).HasMaxLength(50);
        });
        m.Entity<CashMoveVoid>(e => e.HasIndex(x => x.CashMoveId).IsUnique());   // cancelled only once
        m.Entity<Product>(e =>
        {
            e.HasIndex(x => x.NameKey).IsUnique();   // unique name, ignoring case
            e.Property(x => x.Name).HasMaxLength(30);
            e.Property(x => x.NameKey).HasMaxLength(30);
        });
        m.Entity<StockMovement>(e =>
        {
            e.HasIndex(x => new { x.ProductId, x.AtUtc });
            e.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId);
        });
        m.Entity<FoodOrder>(e =>
        {
            e.HasIndex(x => x.No).IsUnique();         // P003 / M012 never twice (null while not paid)
            e.HasIndex(x => x.PaymentId).IsUnique();
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.PcId);                     // food status on a PC screen (every second)
            e.HasMany(x => x.Items).WithOne().HasForeignKey(i => i.FoodOrderId);
        });
        m.Entity<BlockedApp>(e =>
        {
            e.HasIndex(x => x.ExeName).IsUnique();
            e.Property(x => x.ExeName).HasMaxLength(100);
        });
        m.Entity<PendingOrder>(e =>
        {
            e.HasIndex(x => new { x.Status, x.Code });
            e.Property(x => x.Code).HasMaxLength(4);
        });

        m.Entity<QueueEntry>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(QueueRules.NameMax);
            e.Property(x => x.Phone).HasMaxLength(QueueRules.PhoneMax);
            e.Property(x => x.EndNote).HasMaxLength(50);
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.CreatedAtUtc);
            // One PC is never held for two people, enforced by the database too.
            e.HasIndex(x => x.PcId).IsUnique()
                .HasFilter($"\"PcId\" IS NOT NULL AND \"Status\" IN ({(int)QueueStatus.Called}, {(int)QueueStatus.Arrived})");
        });

        SeedC3NetData(m);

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

    // Default C3NeT data, added once by the migration: 3 classes, 24 PCs, 12 packages.
    // PC 1-14 Regular, 15-20 Premium, 21-24 VIP. Prices can be changed later in Settings.
    private static void SeedC3NetData(ModelBuilder m)
    {
        m.Entity<PcClass>().HasData(
            new { Id = 1, Name = "Regular", Kind = SeatClass.Regular },
            new { Id = 2, Name = "Premium", Kind = SeatClass.Premium },
            new { Id = 3, Name = "VIP", Kind = SeatClass.Vip });

        m.Entity<Pc>().HasData(Enumerable.Range(1, 24).Select(n =>
            (object)new { Id = n, Number = n, PcClassId = n <= 14 ? 1 : n <= 20 ? 2 : 3, NeedsCheck = false, QueueReleased = false, Registered = true }).ToArray());

        m.Entity<Package>().HasData(PackagePricing.DefaultPrices.Select((p, i) => (object)new
        {
            Id = i + 1,
            PcClassId = (int)p.Class + 1,
            p.Hours,
            p.Price,
            MemberOnly = p.Hours == PackagePricing.MemberOnlyHours,
            Active = true
        }).ToArray());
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
