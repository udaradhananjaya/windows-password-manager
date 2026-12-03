using System.Windows;
using System.Diagnostics;
using System.Threading;
using System.Windows.Input;
namespace HelloAutofill;
public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        EventManager.RegisterClassHandler(typeof(Window), Keyboard.PreviewKeyDownEvent, new System.Windows.Input.KeyEventHandler(CloseOnEscape));
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        using var startupLock = new Mutex(false, @"Local\HelloAutofill.StartupGuard");
        bool acquired = false;
        try
        {
            try { acquired = startupLock.WaitOne(TimeSpan.FromSeconds(2)); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) { new InstanceWindow("Another copy is starting. Please try again.", false).ShowDialog(); Shutdown(); return; }
            bool others = HasOtherInstances();
            if (others && new InstanceWindow("Hello Autofill is already running, possibly in the system tray. Force closing discards unsaved changes. Close the other instances to use this copy, or keep the existing copy running.", true).ShowDialog() != true) { Shutdown(); return; }
            if (HasOtherInstances()) { new InstanceWindow("Another copy is still running. Exit it from its tray menu and try again.", false).ShowDialog(); Shutdown(); return; }
            var window = new MainWindow(e.Args.Contains("--startup", StringComparer.OrdinalIgnoreCase));
            MainWindow = window;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            window.Show();
        }
        finally { if (acquired) startupLock.ReleaseMutex(); }
    }
    private static bool HasOtherInstances()
    {
        var processes = FindOtherInstances();
        foreach (var process in processes) process.Dispose();
        return processes.Count != 0;
    }
    internal static List<Process> FindOtherInstances()
    {
        using var current = Process.GetCurrentProcess();
        // Restrict termination to this executable name and Windows session.
        if (!string.Equals(current.ProcessName, "HelloAutofill", StringComparison.OrdinalIgnoreCase)) return new();
        var result = new List<Process>();
        foreach (var process in Process.GetProcessesByName("HelloAutofill"))
        {
            try { if (process.Id != current.Id && process.SessionId == current.SessionId) { result.Add(process); continue; } }
            catch (InvalidOperationException) { }
            process.Dispose();
        }
        return result;
    }
    private static void CloseOnEscape(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Escape || sender is not Window window) return;
        e.Handled = true;
        window.Close();
    }
}

