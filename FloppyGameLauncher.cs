using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

internal static class Program
{
    private const string Drive = @"A:\";
    private static readonly object LogLock = new object();

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--probe")
        {
            return IsMediaReady(NormalizeDrive(args[1])) ? 0 : 1;
        }
        if (args.Length == 3 && args[0] == "--identity")
        {
            string identity = ReadDiskIdentity(NormalizeDrive(args[1]));
            if (identity == null)
            {
                return 1;
            }

            File.WriteAllText(args[2], identity);
            return 0;
        }

        bool createdNew;
        using (var mutex = new Mutex(true, @"Local\FloppyGameLauncher", out createdNew))
        {
            if (!createdNew)
            {
                return 0;
            }

            Log("Monitor started for numeric game ID files on " + Drive + ".");
            Application.Run(new MonitorContext(Drive));
            return 0;
        }
    }

    private static string NormalizeDrive(string drive)
    {
        return drive.TrimEnd('\\') + @"\";
    }

    internal static bool ProbeMedia(string drive)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = Application.ExecutablePath,
            Arguments = "--probe " + drive.TrimEnd('\\'),
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        try
        {
            using (var probe = Process.Start(startInfo))
            {
                if (!probe.WaitForExit(2500))
                {
                    probe.Kill();
                    probe.WaitForExit();
                    return false;
                }

                return probe.ExitCode == 0;
            }
        }
        catch (Exception exception)
        {
            Log("Media probe failed: " + exception.Message);
            return false;
        }
    }

    internal static string ProbeDiskIdentity(string drive)
    {
        string outputPath = Path.Combine(Path.GetTempPath(), "FloppyGameLauncher-" + Guid.NewGuid().ToString("N") + ".tmp");
        var startInfo = new ProcessStartInfo
        {
            FileName = Application.ExecutablePath,
            Arguments = "--identity " + drive.TrimEnd('\\') + " \"" + outputPath + "\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        try
        {
            using (var probe = Process.Start(startInfo))
            {
                if (!probe.WaitForExit(2500))
                {
                    probe.Kill();
                    probe.WaitForExit();
                    return null;
                }

                return probe.ExitCode == 0 && File.Exists(outputPath) ? File.ReadAllText(outputPath).Trim() : null;
            }
        }
        catch (Exception exception)
        {
            Log("Raw disk identity probe failed: " + exception.Message);
            return null;
        }
        finally
        {
            try
            {
                File.Delete(outputPath);
            }
            catch
            {
            }
        }
    }

    private static bool IsMediaReady(string drive)
    {
        using (var device = NativeMethods.CreateFile(
            DevicePath(drive),
            0,
            3,
            IntPtr.Zero,
            3,
            0,
            IntPtr.Zero))
        {
            if (!device.IsInvalid)
            {
                uint mediaChangeCount;
                uint bytesReturned;
                if (NativeMethods.DeviceIoControl(
                    device,
                    0x002D0800,
                    IntPtr.Zero,
                    0,
                    out mediaChangeCount,
                    4,
                    out bytesReturned,
                    IntPtr.Zero))
                {
                    return true;
                }
            }
        }

        try
        {
            return new DriveInfo(drive).IsReady;
        }
        catch
        {
            return false;
        }
    }

    private static string ReadDiskIdentity(string drive)
    {
        using (var device = NativeMethods.CreateFile(
            DevicePath(drive),
            0x80000000,
            3,
            IntPtr.Zero,
            3,
            0x20000000,
            IntPtr.Zero))
        {
            if (device.IsInvalid)
            {
                return null;
            }

            const int identityBytes = 33 * 512;
            IntPtr buffer = NativeMethods.VirtualAlloc(IntPtr.Zero, (UIntPtr)32768, 0x3000, 0x04);
            if (buffer == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                uint bytesRead;
                if (!NativeMethods.ReadFile(device, buffer, identityBytes, out bytesRead, IntPtr.Zero) || bytesRead != identityBytes)
                {
                    return null;
                }

                var diskMetadata = new byte[identityBytes];
                Marshal.Copy(buffer, diskMetadata, 0, diskMetadata.Length);
                using (var sha256 = SHA256.Create())
                {
                    var result = new StringBuilder(64);
                    foreach (byte value in sha256.ComputeHash(diskMetadata))
                    {
                        result.Append(value.ToString("x2"));
                    }

                    return result.ToString();
                }
            }
            finally
            {
                NativeMethods.VirtualFree(buffer, UIntPtr.Zero, 0x8000);
            }
        }
    }

    internal static bool DismountVolume(string drive)
    {
        using (var device = NativeMethods.CreateFile(
            DevicePath(drive),
            0xC0000000,
            3,
            IntPtr.Zero,
            3,
            0,
            IntPtr.Zero))
        {
            if (device.IsInvalid)
            {
                return false;
            }

            uint bytesReturned;
            return NativeMethods.DeviceIoControl(
                device,
                0x00090020,
                IntPtr.Zero,
                0,
                IntPtr.Zero,
                0,
                out bytesReturned,
                IntPtr.Zero);
        }
    }

    internal static bool RestartFloppyDevices()
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "pnputil.exe"),
            Arguments = "/restart-device /class FloppyDisk",
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        try
        {
            using (var process = Process.Start(startInfo))
            {
                if (!process.WaitForExit(15000))
                {
                    process.Kill();
                    process.WaitForExit();
                    Log("Floppy device refresh timed out.");
                    return false;
                }

                bool refreshed = process.ExitCode == 0 || process.ExitCode == 1167;
                Log("Floppy device refresh completed; exitCode=" + process.ExitCode + ", accepted=" + refreshed + ".");
                return refreshed;
            }
        }
        catch (Exception exception)
        {
            Log("Floppy device refresh failed: " + exception.Message);
            return false;
        }
    }

    private static string DevicePath(string drive)
    {
        return new string('\\', 2) + @".\" + drive.TrimEnd('\\');
    }

    internal static void Log(string message)
    {
        lock (LogLock)
        {
            File.AppendAllText(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "floppy-autorun.log"),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + Environment.NewLine);
        }
    }
}

internal sealed class MonitorContext : ApplicationContext
{
    private readonly string _drive;
    private readonly object _stateLock = new object();
    private readonly DeviceWindow _window;
    private bool _diskSessionActive;
    private bool? _lastMediaReady;
    private bool _missingIdLogged;
    private string _diskIdentity;
    private string _diskMarker;
    private int _checking;
    private int _refreshing;

    internal MonitorContext(string drive)
    {
        _drive = drive;
        _window = new DeviceWindow(drive, OnDeviceChange, RefreshFloppy, CloseFocusedWindow);
        QueueCheck();
    }

    private void OnDeviceChange(bool removed)
    {
        if (removed)
        {
            lock (_stateLock)
            {
                if (_diskSessionActive)
                {
                    Program.Log("Disk removal event received; resetting the disk session.");
                }

                _diskSessionActive = false;
                _lastMediaReady = false;
                _diskIdentity = null;
                _diskMarker = null;
            }
        }
        else
        {
            QueueCheck();
        }
    }

    private void QueueCheck()
    {
        if (Interlocked.CompareExchange(ref _refreshing, 0, 0) != 0)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _checking, 1, 0) != 0)
        {
            return;
        }

        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                bool ready = Program.ProbeMedia(_drive);
                string marker = ready ? GetOrCreateDiskMarker() : null;
                string identity = ready ? Program.ProbeDiskIdentity(_drive) : null;
                HandleProbeResult(ready, identity, marker);
            }
            catch (Exception exception)
            {
                Program.Log("Disk check failed: " + exception.Message);
            }
            finally
            {
                Interlocked.Exchange(ref _checking, 0);
            }
        });
    }

    private void RefreshFloppy()
    {
        if (Interlocked.CompareExchange(ref _refreshing, 1, 0) != 0)
        {
            return;
        }

        Program.Log("Ctrl+Shift+R pressed; restarting the floppy device.");
        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                if (Program.RestartFloppyDevices())
                {
                    lock (_stateLock)
                    {
                        _diskSessionActive = false;
                        _lastMediaReady = null;
                        _missingIdLogged = false;
                        _diskIdentity = null;
                        _diskMarker = null;
                    }

                    Thread.Sleep(1500);
                }
            }
            finally
            {
                Interlocked.Exchange(ref _refreshing, 0);
                QueueCheck();
            }
        });
    }

    private void CloseFocusedWindow()
    {
        IntPtr window = NativeMethods.GetForegroundWindow();
        if (window == IntPtr.Zero)
        {
            Program.Log("Ctrl+Shift+Q pressed, but no focused window was found.");
            return;
        }

        uint processId;
        NativeMethods.GetWindowThreadProcessId(window, out processId);
        if (processId == 0 || processId == Process.GetCurrentProcess().Id)
        {
            Program.Log("Ctrl+Shift+Q ignored because the focused window cannot be closed safely.");
            return;
        }

        string processName;
        try
        {
            processName = Process.GetProcessById((int)processId).ProcessName;
        }
        catch
        {
            processName = "PID " + processId;
        }

        Program.Log("Ctrl+Shift+Q pressed; closing focused window for " + processName + " in 3 seconds.");
        ThreadPool.QueueUserWorkItem(delegate
        {
            Thread.Sleep(3000);
            uint currentProcessId;
            NativeMethods.GetWindowThreadProcessId(window, out currentProcessId);
            bool sent = NativeMethods.IsWindow(window) &&
                currentProcessId == processId &&
                NativeMethods.PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
            Program.Log("Delayed close request for " + processName + " sent=" + sent + ".");
        });
    }

    private void HandleProbeResult(bool ready, string identity, string marker)
    {
        lock (_stateLock)
        {
            if (!_lastMediaReady.HasValue || _lastMediaReady.Value != ready)
            {
                Program.Log("Media readiness changed; ready=" + ready + ".");
                _lastMediaReady = ready;
            }

            if (ready)
            {
                if (identity != null && _diskIdentity != null && identity != _diskIdentity)
                {
                    Program.Log("Raw disk identity changed; refreshing the mounted volume.");
                    Program.DismountVolume(_drive);
                    _diskSessionActive = false;
                    _missingIdLogged = false;
                }
                if (identity != null)
                {
                    _diskIdentity = identity;
                }
                if (marker != null && _diskMarker != null && marker != _diskMarker)
                {
                    Program.Log("Hidden disk marker changed; resetting the disk session.");
                    _diskSessionActive = false;
                    _missingIdLogged = false;
                }
                if (marker != null)
                {
                    _diskMarker = marker;
                }

                if (!_diskSessionActive)
                {
                    string idFile = FindIdFile();
                    if (idFile == null)
                    {
                        if (!_missingIdLogged)
                        {
                            Program.Log("No numeric .txt game ID file was found on " + _drive + ".");
                            _missingIdLogged = true;
                        }
                    }
                    else
                    {
                        _missingIdLogged = false;
                        LaunchHydraGame(idFile);
                        _diskSessionActive = true;
                    }
                }
            }
            else if (_diskSessionActive)
            {
                Program.Log("Disk is unavailable; resetting the disk session.");
                _diskSessionActive = false;
                _diskIdentity = null;
                _diskMarker = null;
            }

            if (!ready)
            {
                _missingIdLogged = false;
            }
        }
    }

    private string GetOrCreateDiskMarker()
    {
        string folder = Path.Combine(_drive, "things");
        string markerPath = Path.Combine(folder, "disk.id");
        try
        {
            if (File.Exists(markerPath))
            {
                string existingMarker = File.ReadAllText(markerPath).Trim();
                Guid parsedMarker;
                if (Guid.TryParse(existingMarker, out parsedMarker))
                {
                    return parsedMarker.ToString("N");
                }
            }

            Directory.CreateDirectory(folder);
            File.SetAttributes(folder, File.GetAttributes(folder) | FileAttributes.Hidden);
            string marker = Guid.NewGuid().ToString("N");
            File.WriteAllText(markerPath, marker);
            File.SetAttributes(markerPath, File.GetAttributes(markerPath) | FileAttributes.Hidden);
            Program.Log("Created hidden disk marker " + marker + ".");
            return marker;
        }
        catch (Exception exception)
        {
            Program.Log("Hidden disk marker is unavailable: " + exception.Message);
            return null;
        }
    }

    private string FindIdFile()
    {
        var idFiles = new List<string>();
        foreach (string path in Directory.GetFiles(_drive, "*.txt", SearchOption.TopDirectoryOnly))
        {
            string id = Path.GetFileNameWithoutExtension(path);
            long numericId;
            if (Int64.TryParse(id, out numericId) && numericId > 0)
            {
                idFiles.Add(path);
            }
        }

        idFiles.Sort(StringComparer.OrdinalIgnoreCase);
        if (idFiles.Count == 0)
        {
            return null;
        }

        if (idFiles.Count > 1)
        {
            Program.Log("Multiple numeric game ID files were found; using " + Path.GetFileName(idFiles[0]) + ".");
        }

        return idFiles[0];
    }

    private void LaunchHydraGame(string idFile)
    {
        string appId = Path.GetFileNameWithoutExtension(idFile);
        string executable = Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\Programs\Hydra\Hydra.exe");
        Program.Log("Detected " + Path.GetFileName(idFile) + "; Hydra objectId=" + appId + ".");
        if (!File.Exists(executable))
        {
            Program.Log("Hydra executable was not found: " + executable);
            return;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = executable,
                Arguments = "hydralauncher://run?shop=steam&objectId=" + appId,
                WorkingDirectory = Path.GetDirectoryName(executable),
                UseShellExecute = true
            };
            Process process = Process.Start(startInfo);
            Program.Log("Launched " + executable + " (PID " + process.Id + ").");
        }
        catch (Exception exception)
        {
            Program.Log("Launch failed for " + executable + ": " + exception.Message);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _window.Dispose();
        }

        base.Dispose(disposing);
    }
}

internal sealed class DeviceWindow : NativeWindow, IDisposable
{
    private const int WmDeviceChange = 0x0219;
    private const int DbtDeviceArrival = 0x8000;
    private const int DbtDeviceRemoveComplete = 0x8004;
    private const int DbtDeviceTypeVolume = 0x00000002;
    private const int WmHotKey = 0x0312;
    private const int RefreshHotKeyId = 1;
    private const int CloseHotKeyId = 2;
    private readonly int _driveMask;
    private readonly Action<bool> _onChange;
    private readonly Action _onRefresh;
    private readonly Action _onClose;

    internal DeviceWindow(string drive, Action<bool> onChange, Action onRefresh, Action onClose)
    {
        _driveMask = 1 << (Char.ToUpperInvariant(drive[0]) - 'A');
        _onChange = onChange;
        _onRefresh = onRefresh;
        _onClose = onClose;
        CreateHandle(new CreateParams { Caption = "Floppy Game Launcher" });
        bool refreshRegistered = NativeMethods.RegisterHotKey(Handle, RefreshHotKeyId, 0x0002 | 0x0004, 0x52);
        bool closeRegistered = NativeMethods.RegisterHotKey(Handle, CloseHotKeyId, 0x0002 | 0x0004, 0x51);
        Program.Log("Ctrl+Shift+R refresh hotkey registered=" + refreshRegistered + ".");
        Program.Log("Ctrl+Shift+Q close hotkey registered=" + closeRegistered + ".");
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == WmHotKey && message.WParam.ToInt32() == RefreshHotKeyId)
        {
            _onRefresh();
        }
        else if (message.Msg == WmHotKey && message.WParam.ToInt32() == CloseHotKeyId)
        {
            _onClose();
        }

        if (message.Msg == WmDeviceChange &&
            (message.WParam.ToInt32() == DbtDeviceArrival || message.WParam.ToInt32() == DbtDeviceRemoveComplete) &&
            message.LParam != IntPtr.Zero)
        {
            NativeMethods.DevBroadcastVolume volume = (NativeMethods.DevBroadcastVolume)Marshal.PtrToStructure(
                message.LParam,
                typeof(NativeMethods.DevBroadcastVolume));
            if (volume.DeviceType == DbtDeviceTypeVolume && (volume.UnitMask & _driveMask) != 0)
            {
                _onChange(message.WParam.ToInt32() == DbtDeviceRemoveComplete);
            }
        }

        base.WndProc(ref message);
    }

    public void Dispose()
    {
        NativeMethods.UnregisterHotKey(Handle, RefreshHotKeyId);
        NativeMethods.UnregisterHotKey(Handle, CloseHotKeyId);
        DestroyHandle();
    }
}

internal static class NativeMethods
{
    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnregisterHotKey(IntPtr window, int id);

    [StructLayout(LayoutKind.Sequential)]
    internal struct DevBroadcastVolume
    {
        internal int Size;
        internal int DeviceType;
        internal int Reserved;
        internal int UnitMask;
        internal short Flags;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern SafeFileHandle CreateFile(
        string name,
        uint access,
        uint share,
        IntPtr security,
        uint creation,
        uint flags,
        IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint controlCode,
        IntPtr inputBuffer,
        uint inputBufferSize,
        out uint outputBuffer,
        uint outputBufferSize,
        out uint bytesReturned,
        IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint controlCode,
        IntPtr inputBuffer,
        uint inputBufferSize,
        IntPtr outputBuffer,
        uint outputBufferSize,
        out uint bytesReturned,
        IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ReadFile(
        SafeFileHandle device,
        IntPtr buffer,
        uint bytesToRead,
        out uint bytesRead,
        IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr VirtualAlloc(
        IntPtr address,
        UIntPtr size,
        uint allocationType,
        uint protection);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool VirtualFree(
        IntPtr address,
        UIntPtr size,
        uint freeType);
}
