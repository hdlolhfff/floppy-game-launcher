using System;
using System.Reflection;
using System.Threading;
using System.Windows;

[assembly: AssemblyTitle("Floppy Game Launcher")]
[assembly: AssemblyDescription("Windows taskbar and tray launcher for floppy game disks")]
[assembly: AssemblyProduct("Floppy Game Launcher")]
[assembly: AssemblyVersion("2.0.0.0")]

namespace Floppy
{
    internal static class Program
    {
        private const string OpenEvent = @"Local\FloppyGameLauncher.OpenWindow.2";
        private const string Instance = @"Local\FloppyGameLauncher";

        [STAThread]
        private static int Main(string[] args)
        {
            Native.SilentDriveErrors();
            try
            {
                if (args.Length == 1 && args[0] == "--scan") return Disk.ScanWorker();
                bool show = args.Length == 1 && args[0] == "--show";
                if (args.Length > 0 && !show) return 2;
                bool first;
                using (var single = new Mutex(false, Instance, out first))
                using (var open = new EventWaitHandle(false, EventResetMode.AutoReset, OpenEvent))
                {
                    if (!first) { open.Set(); return 0; }
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    var dashboard = new Dashboard(show);
                    var signal = ThreadPool.RegisterWaitForSingleObject(open, delegate {
                        if (!app.Dispatcher.HasShutdownStarted)
                            app.Dispatcher.BeginInvoke(new Action(dashboard.Restore));
                    }, null, Timeout.Infinite, false);
                    try { return app.Run(dashboard.Window); }
                    finally { signal.Unregister(null); dashboard.Dispose(); }
                }
            }
            catch (Exception error)
            {
                Log.Write("Launcher error. " + error);
                return 1;
            }
        }
    }
}
