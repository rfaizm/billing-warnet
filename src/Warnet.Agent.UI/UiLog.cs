using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Warnet.Agent.UI;

// Small log of the lock screen: start, exit, and crashes (so we can see why it closed).
// File: %LOCALAPPDATA%\Warnet\agent-ui.log. Never logs ticket codes, PINs or keys.
public static class UiLog
{
    private static readonly string File = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Warnet", "agent-ui.log");

    public static void Write(string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(File)!);
            System.IO.File.AppendAllText(File, $"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch { /* logging must never break the lock screen */ }
    }

    // Catch every unhandled error. In kiosk mode the window keeps running instead of closing.
    public static void WatchCrashes(Application app, bool keepRunning)
    {
        app.DispatcherUnhandledException += (_, e) =>
        {
            Write($"ERROR (UI): {e.Exception}");
            e.Handled = keepRunning;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Write($"CRASH: {e.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Write($"ERROR (task): {e.Exception.GetBaseException().Message}");
            e.SetObserved();
        };
    }
}
