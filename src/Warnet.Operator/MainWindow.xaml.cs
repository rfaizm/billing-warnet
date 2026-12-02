using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Warnet.Infrastructure;

namespace Warnet.Operator;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        // Database file: C:\ProgramData\Warnet\warnet.db (TRD section 10).
        var dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Warnet");
        Directory.CreateDirectory(dataDir);
        var dbPath = Path.Combine(dataDir, "warnet.db");

        // Services = shared objects the Blazor pages can ask for.
        var services = new ServiceCollection();
        services.AddWpfBlazorWebView();
        services.AddMudServices();
        services.AddDbContextFactory<WarnetDbContext>(o => o.UseSqlite($"Data Source={dbPath}"));
        services.AddSingleton<OperatorAccounts>();
        var provider = services.BuildServiceProvider();

        // Create the database on first run, or add new tables after an update.
        // ponytail: no backup before migrating yet; BackupJob arrives in M8 (TRD section 10).
        using (var db = provider.GetRequiredService<IDbContextFactory<WarnetDbContext>>().CreateDbContext())
        {
            db.Database.Migrate();
            db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;"); // saved in the file, safe to repeat
        }

        Resources.Add("services", provider);
        InitializeComponent();
    }
}
