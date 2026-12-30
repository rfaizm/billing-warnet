using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

public static class ServerSetup
{
#if DEBUG
    // DEV ONLY: <repo>\f&b (the folder next to Warnet.sln), found from the running app's folder. WARNET_DEV_PHOTOS overrides it.
    private static string? DevPhotoFolder()
    {
        if (Environment.GetEnvironmentVariable("WARNET_DEV_PHOTOS") is { Length: > 0 } env) return env;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Warnet.sln"))) return Path.Combine(dir.FullName, "f&b");
        return null;
    }
#endif

    private static IResult Photo(string? path, HttpContext http)
    {
        if (path is null) return Results.NotFound();
        http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        return Results.File(path, "image/jpeg");
    }

    // Register the database and all server services.
    public static IServiceCollection AddWarnetServer(this IServiceCollection services, string dbPath, MidtransOptions midtrans)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        services.AddDbContextFactory<WarnetDbContext>(o => o.UseSqlite($"Data Source={dbPath}"));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<OperatorSession>();
        services.AddSingleton<OperatorService>();
        services.AddSingleton<ShiftService>();

        // Alur 2: selling, payments, printing, session clock.
        services.AddSingleton(midtrans);
        services.AddSingleton(new MidtransClient(new HttpClient { Timeout = TimeSpan.FromSeconds(15) }, midtrans));
        services.AddSingleton<WriteLock>();
        services.AddSingleton<OpenPayments>();
        services.AddSingleton<SaleService>();
        services.AddSingleton<DashboardService>();
        services.AddSingleton<SessionTicker>();
        services.AddSingleton<PreviewPrinter>();
        services.AddSingleton<ITicketPrinter>(sp => sp.GetRequiredService<PreviewPrinter>());

        // Alur 3: customer PCs connect over SignalR.
        services.AddSingleton<HeartbeatMonitor>();
        services.AddSingleton<OrderService>();
        services.AddSingleton<MemberService>();

        // Alur 5: cash book, shift close, owner PIN.
        services.AddSingleton<OwnerPinService>();
        services.AddSingleton<OwnerGate>();
        services.AddSingleton<TransactionService>();
        services.AddSingleton<ShiftCloseService>();
        services.AddSingleton<ReportService>();

        // Alur 6: kendali PC.
        services.AddSingleton<PcLive>();
        services.AddSingleton<PcControlService>();
        services.AddSingleton<WakeOnLan>();

        // Alur 7: Tarik / Tambah Kas.
        services.AddSingleton<CashService>();

        // Alur 8: F&B, stock, food orders. Photos live beside the database (follows WARNET_DB).
        services.AddSingleton(new PhotoStore(Path.Combine(Path.GetDirectoryName(dbPath)!, "product-photos")));
        services.AddSingleton<FoodService>();
        services.AddSingleton<StockService>();
        services.AddSingleton<AgentService>();
        services.AddSingleton<QueueService>();   // Alur 9: antrean
        services.AddSingleton<ConnectionService>();   // Alur 10: koneksi putus, aplikasi mati
        // Alur 11: setup, pairing, Pengaturan, backup. Banner pictures and backups live next to the database.
        var dataFolder = Path.GetDirectoryName(dbPath)!;
        services.AddSingleton<PairingService>();
        services.AddSingleton<StartingDataService>();   // Alur 12 Data Awal
        services.AddSingleton(sp => new SettingsService(sp.GetRequiredService<IDbContextFactory<WarnetDbContext>>(), sp.GetRequiredService<TimeProvider>(), dataFolder));
        services.AddSingleton(sp => new QrisKeyService(sp.GetRequiredService<IDbContextFactory<WarnetDbContext>>(), sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<MidtransClient>(), midtrans));
        services.AddSingleton<PrinterService>();
        services.AddSingleton(sp => new BackupService(sp.GetRequiredService<IDbContextFactory<WarnetDbContext>>(), sp.GetRequiredService<TimeProvider>(), dbPath));
        services.AddHostedService(sp => sp.GetRequiredService<BackupService>());
        services.AddSingleton<SetupService>();
        services.AddSingleton<InternetMonitor>();     // Alur 10: internet mati -> QRIS off
        services.AddHostedService(sp => sp.GetRequiredService<InternetMonitor>());
        services.AddSingleton<AgentNotifier>();
        services.AddSignalR();
        services.AddHostedService(sp => sp.GetRequiredService<SessionTicker>());
        services.AddHostedService(sp => sp.GetRequiredService<AgentNotifier>());
        services.AddHostedService<PaymentPoller>();
        return services;
    }

    // Web addresses of the server: the hub for PCs and a health check.
    public static WebApplication MapWarnetEndpoints(this WebApplication app)
    {
        app.MapHub<AgentHub>("/hubs/agent");
        app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
        // Alur 11 pairing (TRD 7.1): a new PC asks with its code, then polls until the operator registered it.
        app.MapPost("/api/pairing/request", (Warnet.Contracts.PairingRequest req, PairingService pairing, HttpContext http) =>
            Results.Ok(pairing.Request(req, http.Connection.RemoteIpAddress is { } a
                ? (System.Net.IPAddress.IsLoopback(a) ? "127.0.0.1" : a.MapToIPv4().ToString()) : "?")));
        app.MapGet("/api/pairing/status", (string code, PairingService pairing) => Results.Ok(pairing.Status(code)));
        // Alur 11: banner picture on the PC lock screens (our own file names only).
        app.MapGet("/banner/{name}", (string name, SettingsService settings) =>
            settings.BannerPath(name) is { } path ? Results.File(path, name.EndsWith(".png") ? "image/png" : "image/jpeg") : Results.NotFound());
        // Alur 8: product photos for the customer PCs (only our own random file names).
        // A changed photo gets a new file name, so each file can be cached forever (no reload, no database read).
        app.MapGet("/photos/{name}", (string name, PhotoStore photos, HttpContext http) => Photo(photos.PathOf(name), http));
        app.MapGet("/photos/t/{name}", (string name, PhotoStore photos, HttpContext http) => Photo(photos.ThumbPathOf(name), http));
#if DEBUG
        // DEV ONLY: FakeAgent cannot receive a real Wake-on-LAN packet, so a switched-off fake PC asks here.
        app.MapGet("/api/dev/woken/{mac}", (string mac, PcLive live) => Results.Ok(live.TakeWoken(mac)));
#endif
        return app;
    }

    // Run at app start: update the database tables, then add demo data if empty.
    public static void InitializeDatabase(IServiceProvider sp)
    {
        var factory = sp.GetRequiredService<IDbContextFactory<WarnetDbContext>>();
        using (var db = factory.CreateDbContext())
        {
            // Alur 11: after an upgrade with database changes, keep a copy of the old database first.
            if (BackupService.NeedsUpgradeCopy(db.Database.GetPendingMigrations().Count(), db.Database.GetAppliedMigrations().Any()))
                BackupService.CopyBeforeUpgrade(sp.GetRequiredService<BackupService>().DatabasePath, Fmt.ToJakarta(DateTime.UtcNow));
            db.Database.Migrate();
        }
        sp.GetRequiredService<QrisKeyService>().LoadAsync().GetAwaiter().GetResult();   // Alur 11: the stored Midtrans key
#if DEBUG
        // DEV ONLY: WARNET_NO_SEED=1 starts an empty database in the first-setup wizard (no demo data).
        if (Environment.GetEnvironmentVariable("WARNET_NO_SEED") == "1") return;
        DevSeed.AddDemoOperators(factory);
        MemberService.AddDemoMembers(factory, DateTime.UtcNow); // dev data only (Debug build)
        OwnerPinService.AddDevPin(factory);                       // dev owner PIN 123456 (Debug build only)
        FoodService.AddDemoProducts(factory, DateTime.UtcNow);    // sample food & drinks (Debug build only)
        FoodService.ImportDevPhotos(factory, sp.GetRequiredService<PhotoStore>(), DevPhotoFolder());   // Faiz's photos in <repo>\f&b (Debug only)
#endif
    }
}

#if DEBUG
// DEV / DEMO ONLY (Debug build): two test operators with password "1234".
// A real installation starts with the first-setup wizard (Alur 11).
public static class DevSeed
{
    public const string DemoPassword = "1234";

    public static void AddDemoOperators(IDbContextFactory<WarnetDbContext> factory)
    {
        using var db = factory.CreateDbContext();
        if (db.Operators.Any()) return;
        db.Operators.Add(new Operator("budi", "Budi", OperatorService.HashPassword(DemoPassword)));
        db.Operators.Add(new Operator("andi", "Andi", OperatorService.HashPassword(DemoPassword)));
        db.SaveChanges();
    }
}
#endif
