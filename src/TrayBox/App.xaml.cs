using System;
using static TrayText;
using System.IO;
using Microsoft.UI.Xaml;
namespace TrayBoxFluent;
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--watch")
        {
            if (int.TryParse(args[1], out int pid)) TrayEngine.Watch(pid, args[2]);
            return;
        }
        StartInterface();
    }

    private static void StartInterface()
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ => {
            var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            System.Threading.SynchronizationContext.SetSynchronizationContext(new Microsoft.UI.Dispatching.DispatcherQueueSynchronizationContext(queue));
            new App();
        });
    }
}

public partial class App : Application
{
    internal static string IconPath { get; } = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
    private TrayHost host;
    public App() { InitializeComponent(); }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var command = Environment.GetCommandLineArgs();
        if (command.Length != 1) { Exit(); return; }
        try { host = new TrayHost(this, command); }
        catch (Exception error)
        {
                System.Windows.Forms.MessageBox.Show(TextFor(TextKey.StartupFailed) + Environment.NewLine + error.Message, "TrayBox", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
            Exit();
        }
    }
}
