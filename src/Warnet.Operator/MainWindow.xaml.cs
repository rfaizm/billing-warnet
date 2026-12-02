using System.IO;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MudBlazor.Services;
using Warnet.Server;

namespace Warnet.Operator;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        // Database file: C:\ProgramData\Warnet\warnet.db (TRD section 10).
        var dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Warnet");
        Directory.CreateDirectory(dataDir);
        var dbPath = Path.Combine(dataDir, "warnet.db");

        // One set of services for both the web server and the Blazor pages,
        // so they share the same database and (later) the same live PC list.
        var builder = WarnetServer.CreateBuilder(dbPath);
        builder.Services.AddWpfBlazorWebView();
        builder.Services.AddMudServices();
        var server = builder.Build();
        WarnetServer.Setup(server);

        try
        {
            server.Start(); // runs in the background; the window stays responsive
        }
        catch (IOException)
        {
            // ponytail: no single-instance guard yet (TRD section 3.2), this message covers the common case.
            MessageBox.Show(
                "Port 5000 sudah dipakai. Mungkin aplikasi operator sudah berjalan.",
                "Warnet Operator", MessageBoxButton.OK, MessageBoxImage.Error);
            Application.Current.Shutdown();
            return;
        }

        Resources.Add("services", server.Services);
        InitializeComponent();
    }
}
