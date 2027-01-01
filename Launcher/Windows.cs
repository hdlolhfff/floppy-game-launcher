using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace Floppy
{
    internal static class Native
    {
        internal const int Hotkey = 0x312, DeviceChange = 0x219;
        internal const int Arrived = 0x8000, Removed = 0x8004;
        internal const int RefreshKey = 1, CloseKey = 2;
        [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint flags);
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out int pid);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        internal static void SilentDriveErrors() { SetErrorMode(0x0001 | 0x8000); }
        internal static void DarkTitle(IntPtr hwnd)
        {
            int on = 1, color = 0x201915;
            DwmSetWindowAttribute(hwnd, 20, ref on, 4);
            DwmSetWindowAttribute(hwnd, 35, ref color, 4);
        }

        internal static bool Register(IntPtr window, int key)
        {
            uint letter = key == RefreshKey ? 'R' : 'Q';
            bool ok = RegisterHotKey(window, key, 0x4000 | 0x0002 | 0x0004, letter);
            int error = Marshal.GetLastWin32Error();
            Log.Write("Ctrl+Shift+" + (char)letter + (ok ? " registered." : " unavailable. Windows error " + error + "."));
            return ok;
        }

        internal static bool IsDriveA(IntPtr data)
        {
            // DEV_BROADCAST_VOLUME header, device type and drive-letter bit mask.
            return data != IntPtr.Zero && Marshal.ReadInt32(data) >= 16 &&
                Marshal.ReadInt32(data, 4) == 2 && (Marshal.ReadInt32(data, 12) & 1) != 0;
        }

        // This USB drive can retain a directory listing across disk swaps. Use
        // the existing native device refresh only in an already privileged session.
        // A normal desktop launch performs a plain rescan with no UAC prompt.
        internal static bool RefreshDevice()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                    {
                        Log.Write("Refreshing by rescan in this session.");
                        return false;
                    }
                }
                var command = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"),
                    "/restart-device /class FloppyDisk") { UseShellExecute = false, CreateNoWindow = true };
                using (var refresh = Process.Start(command))
                {
                    if (!refresh.WaitForExit(15000))
                    {
                        try { refresh.Kill(); } catch (InvalidOperationException) { }
                        Log.Write("USB refresh timed out. Rescanning.");
                        return true;
                    }
                    // The TEAC drive disconnects during a successful restart (1167).
                    Log.Write("USB floppy refresh returned " + refresh.ExitCode + ".");
                    return refresh.ExitCode == 0 || refresh.ExitCode == 1167;
                }
            }
            catch (Exception e) { Log.Write("USB refresh failed. " + e.Message); return false; }
        }

        private static int closePending;
        internal static async void CloseFocusedWindow(IntPtr ownWindow, CancellationToken stopped)
        {
            IntPtr window = GetForegroundWindow();
            int pid;
            uint thread = GetWindowThreadProcessId(window, out pid);
            if (window == IntPtr.Zero || window == ownWindow || window == GetShellWindow() ||
                window == GetDesktopWindow() || thread == 0 || pid == 0 || pid == Process.GetCurrentProcess().Id)
            {
                Log.Write("Ctrl+Shift+Q ignored. No eligible focused window.");
                return;
            }
            if (Interlocked.Exchange(ref closePending, 1) != 0) return;
            try
            {
                Log.Write("Ctrl+Shift+Q scheduled a close for PID " + pid + " in 3 seconds.");
                await Task.Delay(3000, stopped);
                int now;
                bool same = GetWindowThreadProcessId(window, out now) == thread && pid == now;
                bool sent = same && PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
                Log.Write("Close request for PID " + pid + (sent ? " sent." : " skipped or unavailable."));
            }
            catch (OperationCanceledException) { }
            finally { Interlocked.Exchange(ref closePending, 0); }
        }
    }
}
