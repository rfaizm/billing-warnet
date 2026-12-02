using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Warnet.Contracts;
using Warnet.Core;
using Warnet.Infrastructure;

namespace Warnet.Server;

/// <summary>
/// The web server inside the operator app (TRD section 3.1). Customer PCs talk to it over the LAN.
/// </summary>
public static class WarnetServer
{
    /// <summary>0.0.0.0 = listen on every network card, so other PCs on the LAN can connect (TRD section 6).</summary>
    public const string DefaultUrl = "http://0.0.0.0:5000";

    /// <summary>Where the agent's PC id is kept for one request, after its token was checked.</summary>
    internal const string PcIdKey = "PcId";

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
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<OperatorAccounts>();
        builder.Services.AddSingleton<PcRegistry>();
        builder.Services.AddSingleton<PcPresence>();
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

        app.Use(CheckAgentToken);

        app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

        // Pairing (TRD section 7.1). No token yet, so these two are open to the LAN.
        app.MapPost("/api/pairing/request", (PairingRequestBody body, PcRegistry registry) =>
            registry.RequestPairing(body.Code, body.MachineName, body.MacAddress) switch
            {
                PairingRequestResult.Ok => Results.Ok(),
                PairingRequestResult.CodeInUse => Results.Conflict(),
                PairingRequestResult.TooMany => Results.StatusCode(StatusCodes.Status429TooManyRequests),
                _ => Results.BadRequest(),
            });
        app.MapGet("/api/pairing/status", (string code, PcRegistry registry) => registry.CheckPairing(code));

        app.MapHub<AgentHub>(AgentHubNames.Path);
    }

    /// <summary>
    /// Only paired PCs may use the hub. The SignalR client sends the token as
    /// "Authorization: Bearer ..." or, for WebSockets, as "?access_token=...".
    /// </summary>
    private static async Task CheckAgentToken(HttpContext context, Func<Task> next)
    {
        if (!context.Request.Path.StartsWithSegments(AgentHubNames.Path))
        {
            await next();
            return;
        }

        var token = context.Request.Query["access_token"].ToString();
        var header = context.Request.Headers.Authorization.ToString();
        if (token.Length == 0 && header.StartsWith("Bearer ", StringComparison.Ordinal))
            token = header["Bearer ".Length..];

        var pcId = token.Length == 0
            ? null
            : await context.RequestServices.GetRequiredService<PcRegistry>().FindPcIdByTokenAsync(token);
        if (pcId is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        context.Items[PcIdKey] = pcId.Value;
        await next();
    }
}
