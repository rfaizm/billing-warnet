using System.Windows;
using Warnet.Contracts;

namespace Warnet.Agent.UI;

// Window for "+ Tambah Waktu" while playing.
public partial class TopUpWindow : Window
{
    public TopUpWindow(AgentClient client)
    {
        InitializeComponent();
        TopUp.CloseRequested += Close;
        Loaded += async (_, _) => await TopUp.InitAsync(client, inGrace: false);
    }

    public void Sync(PcStateDto s) => TopUp.Sync(s);
    public void ShowError(string message) => TopUp.ShowError(message);
}
