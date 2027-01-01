using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Forms = System.Windows.Forms;

namespace Floppy
{
    internal sealed class Dashboard : IDisposable
    {
        internal readonly Window Window;
        private readonly bool explicitOpen;
        private readonly Button launch, scan;
        private readonly Forms.NotifyIcon tray;
        private readonly Forms.ToolStripMenuItem trayLaunch, trayScan;
        private readonly System.Drawing.Icon smallIcon;
        private readonly Session session = new Session();
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private IntPtr handle;
        private bool refreshKey, closeKey, quitting, refreshing, reading, pendingArrival;
        private int generation;
        private string displayedId;

        private T UI<T>(string name) where T : class { return (T)Window.FindName(name); }
        private static Stream Resource(string name)
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        }

        internal Dashboard(bool show)
        {
            explicitOpen = show;
            using (var xaml = Resource("Dashboard.xaml")) Window = (Window)XamlReader.Load(xaml);
            using (var stream = Resource("Floppy.ico"))
            {
                var frames = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad).Frames;
                Window.Icon = frames[frames.Count - 1];
                UI<Image>("Art").Source = Window.Icon;
            }
            using (var stream = Resource("Floppy.ico")) smallIcon = new System.Drawing.Icon(stream, 32, 32);
            if (!show)
            {
                Window.ShowActivated = false;
                Window.WindowState = WindowState.Minimized;
            }
            launch = UI<Button>("Launch");
            scan = UI<Button>("Scan");
            launch.Click += delegate { ManualLaunch(); };
            scan.Click += delegate { ReadDisk(false, false, 0); };
            UI<Button>("ViewLog").Click += delegate { ViewLog(true); };
            UI<Button>("Back").Click += delegate { ViewLog(false); };
            UI<Button>("RefreshLog").Click += delegate { ViewLog(true); };
            Window.PreviewKeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e) {
                if (e.Key == System.Windows.Input.Key.Escape && UI<Grid>("History").IsVisible)
                { ViewLog(false); e.Handled = true; }
            };

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open Floppy Game Launcher", null, delegate { Restore(); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            trayLaunch = new Forms.ToolStripMenuItem("Launch game", null, delegate { ManualLaunch(); });
            trayLaunch.Enabled = false;
            trayScan = new Forms.ToolStripMenuItem("Rescan disk", null, delegate { ReadDisk(false, false, 0); });
            menu.Items.Add(trayLaunch);
            menu.Items.Add(trayScan);
            menu.Items.Add("Activity log", null, delegate { Restore(); ViewLog(true); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit launcher", null, delegate { quitting = true; Window.Close(); });
            tray = new Forms.NotifyIcon { Icon = smallIcon, Text = "Floppy Game Launcher", ContextMenuStrip = menu };
            tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e) {
                if (e.Button == Forms.MouseButtons.Left) Restore();
            };
            Window.SourceInitialized += Initialized;
            Window.Closing += Closing;
            Application.Current.SessionEnding += delegate { quitting = true; };
        }

        private void Initialized(object sender, EventArgs e)
        {
            handle = new WindowInteropHelper(Window).Handle;
            Native.DarkTitle(handle);
            HwndSource.FromHwnd(handle).AddHook(Messages);
            tray.Visible = true;
            Log.Write("Floppy Game Launcher 2.0 started.");
            refreshKey = Native.Register(handle, Native.RefreshKey);
            closeKey = Native.Register(handle, Native.CloseKey);
            ReadDisk(!explicitOpen, false, 0);
        }

        private IntPtr Messages(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == Native.Hotkey)
            {
                if (w.ToInt32() == Native.RefreshKey && refreshKey) { handled = true; RefreshAndLaunch(); }
                if (w.ToInt32() == Native.CloseKey && closeKey)
                {
                    handled = true;
                    Native.CloseFocusedWindow(handle, stop.Token);
                }
            }
            if (msg == Native.DeviceChange && (w.ToInt32() == Native.Arrived ||
                w.ToInt32() == Native.Removed) && Native.IsDriveA(l) && !refreshing)
            {
                if (w.ToInt32() == Native.Removed)
                {
                    generation++;
                    pendingArrival = false;
                    reading = false;
                    session.Removed();
                    ShowDisk(new Disk(Media.Empty), "", false);
                    Log.Write("Drive A removed. Disk session reset.");
                }
                else if (reading) pendingArrival = true;
                else ReadDisk(true, false, 650);
            }
            return IntPtr.Zero;
        }

        private async void RefreshAndLaunch()
        {
            if (refreshing) return;
            refreshing = true;
            generation++;
            pendingArrival = false;
            Log.Write("Ctrl+Shift+R pressed. Refreshing drive A.");
            Busy();
            try
            {
                bool restarted = await Task.Run(() => Native.RefreshDevice());
                if (restarted) await Task.Delay(1650, stop.Token);
                if (stop.IsCancellationRequested) return;
                session.Removed();
                ReadDisk(true, true, 0);
            }
            catch (OperationCanceledException) { }
            finally { refreshing = false; }
        }

        private void ManualLaunch()
        {
            if (!reading && !refreshing && launch.IsEnabled) ReadDisk(false, true, 0);
        }

        private void Busy()
        {
            launch.IsEnabled = trayLaunch.Enabled = scan.IsEnabled = trayScan.Enabled = false;
            SetStatus("Reading disk", "#B6AEFF");
        }

        private async void ReadDisk(bool automatic, bool manual, int delay)
        {
            if (stop.IsCancellationRequested) return;
            int request = ++generation;
            string expected = manual && !automatic ? displayedId : null;
            reading = true;
            Busy();
            try
            {
                if (delay > 0) await Task.Delay(delay, stop.Token);
                if (request != generation) return;
                Disk disk = await Task.Run(() => Disk.Probe());
                if (request != generation || stop.IsCancellationRequested) return;
                if (automatic && disk.State == Media.Empty)
                {
                    await Task.Delay(1200, stop.Token);
                    if (request != generation) return;
                    disk = await Task.Run(() => Disk.Probe());
                }
                if (request != generation || stop.IsCancellationRequested) return;
                string title = await Task.Run(() => Hydra.Title(disk.Id));
                if (request != generation || stop.IsCancellationRequested) return;
                bool installed = Hydra.Installed();
                ShowDisk(disk, title, installed);
                if (disk.State == Media.Ready)
                    Log.Write((disk.Multiple ? "Multiple ID files. Selected " : "Detected ") +
                        disk.FileName + " on A. Hydra ID " + disk.Id + ".");
                else Log.Write("Drive A scan. " + disk.State + ".");
                if (expected != null && expected != disk.Id && disk.State == Media.Ready)
                {
                    Log.Write("The disk changed before launch. Review the new selection.");
                    SetStatus("Disk changed", "#FFC77D");
                }
                else if (session.NeedsLaunch(disk, automatic, manual))
                {
                    if (!installed) { Log.Write("Hydra link handler unavailable."); return; }
                    Hydra.Launch(disk.Id);
                    session.Sent(disk);
                    Log.Write("Sent steam:" + disk.Id + " to Hydra.");
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                Log.Write("Disk operation failed. " + error.Message);
                if (request == generation) SetStatus("Check activity log", "#FFC77D");
            }
            finally
            {
                if (request == generation)
                {
                    reading = false;
                    scan.IsEnabled = trayScan.Enabled = true;
                    if (pendingArrival)
                    {
                        pendingArrival = false;
                        ReadDisk(true, false, 650);
                    }
                }
            }
        }

        private void SetStatus(string message, string color)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            UI<TextBlock>("Status").Text = message;
            UI<TextBlock>("Status").Foreground = UI<Ellipse>("Light").Fill = brush;
        }

        private void ShowDisk(Disk disk, string title, bool installed)
        {
            bool ready = disk.State == Media.Ready;
            displayedId = ready ? disk.Id : null;
            launch.IsEnabled = trayLaunch.Enabled = ready && installed;
            scan.IsEnabled = trayScan.Enabled = true;
            UI<Image>("Art").Opacity = ready ? 1 : 0.58;
            string detail;
            if (ready)
            {
                if (!installed) SetStatus("Hydra unavailable", "#FFC77D");
                else if (disk.Multiple) SetStatus("Multiple game IDs", "#FFC77D");
                else SetStatus("Disk ready", "#77E4BA");
                detail = Disk.Root + disk.FileName + "   ·   Hydra";
            }
            else
            {
                title = "Floppy drive A:";
                if (disk.State == Media.NoId)
                {
                    SetStatus("No game ID", "#FFC77D");
                    detail = "Expected a numeric .txt filename.";
                }
                else if (disk.State == Media.Error)
                {
                    SetStatus("Read failed", "#FFC77D");
                    detail = "Check the disk and rescan.";
                }
                else
                {
                    SetStatus("Waiting for disk", "#AEB8CD");
                    detail = "Insert a game disk to get started.";
                }
            }
            UI<TextBlock>("Game").Text = title;
            UI<TextBlock>("Detail").Text = detail;
        }

        private void ViewLog(bool show)
        {
            UI<Grid>("Main").Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            UI<Grid>("History").Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show)
            {
                var lines = UI<TextBox>("Lines");
                lines.Text = Log.Recent();
                lines.ScrollToHome();
            }
        }

        internal void Restore()
        {
            Window.ShowActivated = true;
            if (!Window.IsVisible) Window.Show();
            Window.WindowState = WindowState.Normal;
            Window.Activate();
        }

        private void Closing(object sender, CancelEventArgs e)
        {
            if (quitting) return;
            e.Cancel = true;
            Window.Hide();
        }

        public void Dispose()
        {
            stop.Cancel();
            generation++;
            if (refreshKey) Native.UnregisterHotKey(handle, Native.RefreshKey);
            if (closeKey) Native.UnregisterHotKey(handle, Native.CloseKey);
            tray.Visible = false;
            tray.ContextMenuStrip.Dispose();
            tray.Dispose();
            smallIcon.Dispose();
            stop.Dispose();
        }
    }
}
