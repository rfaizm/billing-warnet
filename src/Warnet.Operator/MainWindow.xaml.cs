using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace Warnet.Operator;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        // Services = shared objects the Blazor pages can ask for.
        var services = new ServiceCollection();
        services.AddWpfBlazorWebView();
        services.AddMudServices();
        Resources.Add("services", services.BuildServiceProvider());

        InitializeComponent();
    }
}
