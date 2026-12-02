using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Warnet.Infrastructure;

namespace Warnet.Server;

/// <summary>
/// The web server inside the operator app (TRD section 3.1). Customer PCs talk to it over the LAN.
/// </summary>
public static class WarnetServer
{
    /// <summary>0.0.0.0 = listen on every network card, so other PCs on the LAN can connect (TRD section 6).</summary>
    public const string DefaultUrl = "http://0.0.0.0:5000";

    /// <summary>
    /// Step 1: make the builder. The caller can still add its own services
    /// (the operator app adds Blazor and MudBlazor) before calling Build().
    /// </summary>
    public static WebApplicationBuilder CreateBuilder(string dbPath, string url = DefaultUrl)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls(url);

        builder.Services.AddSignalR();
        builder.Services.AddDbContextFactory<WarnetDbContext>(o => o.UseSqlite($"Data Source={dbPath}"));
        builder.Services.AddSingleton<OperatorAccounts>();
        return builder;
    }

    /// <summary>Step 2: after Build(), prepare the database and add the web addresses. Then call Start().</summary>
    public static void Setup(WebApplication app)
    {
        // Create the database on first run, or add new tables after an update.
        // ponytail: no backup before migrating yet; BackupJob arrives in M8 (TRD section 10).
        using (var db = app.Services.GetRequiredService<IDbContextFactory<WarnetDbContext>>().CreateDbContext())
        {
            db.Database.Migrate();
            db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;"); // saved in the file, safe to repeat
        }

        app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
        app.MapHub<AgentHub>("/hubs/agent");
    }
}
