using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.Win32;

namespace Floppy
{
    internal enum Media { Empty, NoId, Ready, Error }

    internal sealed class Disk
    {
        internal const string Root = @"A:\";
        internal readonly Media State;
        internal readonly string Id, FileName, Marker;
        internal readonly bool Multiple;

        internal Disk(Media state, string id = "", string file = "", string marker = "", bool multiple = false)
        {
            State = state; Id = id; FileName = file; Marker = marker; Multiple = multiple;
        }

        internal static string Number(string text)
        {
            long n;
            if (String.IsNullOrEmpty(text) || text.Any(c => c < '0' || c > '9') ||
                !Int64.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n <= 0)
                return null;
            return n.ToString(CultureInfo.InvariantCulture);
        }

        private static string ReadMarker(string dir)
        {
            try
            {
                var marker = new FileInfo(Path.Combine(dir, "disk.id"));
                if (!marker.Exists || marker.Length > 128 || (marker.Attributes & FileAttributes.ReparsePoint) != 0)
                    return "";
                Guid id;
                if (Guid.TryParse(File.ReadAllText(marker.FullName).Trim(), out id))
                    return id.ToString("N");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return "";
        }

        private static string[] Candidates(string directory)
        {
            return Directory.GetFiles(directory, "*.txt", SearchOption.TopDirectoryOnly)
                .Where(p => String.Equals(Path.GetExtension(p), ".txt", StringComparison.OrdinalIgnoreCase)
                            && Number(Path.GetFileNameWithoutExtension(p)) != null)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        }

        // Read filenames only. The contents of game .txt files are never interpreted.
        internal static Disk Read(string root)
        {
            if (!Directory.Exists(root)) return new Disk(Media.Empty);
            string things = Path.Combine(root, "things");
            string[] files = Candidates(root);
            bool useThings = Directory.Exists(things) &&
                (File.GetAttributes(things) & FileAttributes.ReparsePoint) == 0;
            string marker = useThings ? ReadMarker(things) : "";
            string prefix = "";
            if (files.Length == 0 && useThings)
            {
                files = Candidates(things);
                prefix = @"things\";
            }
            if (files.Length == 0) return new Disk(Media.NoId);
            return new Disk(Media.Ready, Number(Path.GetFileNameWithoutExtension(files[0])),
                prefix + Path.GetFileName(files[0]), marker, files.Length > 1);
        }

        // Limit each physical read to a disposable, windowless process. A stalled
        // drive cannot hang the taskbar, delay a hotkey or hold the UI open on exit.
        internal static int ScanWorker()
        {
            Disk d;
            try { d = Read(Root); }
            catch (Exception e) { Log.Write("Drive read failed. " + e.Message); d = new Disk(Media.Error); }
            using (var output = new BinaryWriter(Console.OpenStandardOutput()))
            {
                output.Write((byte)d.State);
                output.Write(d.Id); output.Write(d.FileName); output.Write(d.Marker); output.Write(d.Multiple);
            }
            return 0;
        }

        internal static Disk Probe()
        {
            try
            {
                var info = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--scan")
                    { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
                using (var child = Process.Start(info))
                {
                    if (!child.WaitForExit(8000))
                    {
                        try { child.Kill(); } catch (InvalidOperationException) { }
                        throw new TimeoutException("The drive did not respond in 8 seconds.");
                    }
                    if (child.ExitCode != 0) throw new IOException("The scan process failed.");
                    using (var input = new BinaryReader(child.StandardOutput.BaseStream))
                        return new Disk((Media)input.ReadByte(), input.ReadString(), input.ReadString(),
                            input.ReadString(), input.ReadBoolean());
                }
            }
            catch (Exception e) { Log.Write("Scan failed. " + e.Message); return new Disk(Media.Error); }
        }
    }

    // Device arrival can be delivered more than once. A rescan alone never runs
    // a game. Keep the last successful request until removal or an explicit retry.
    internal sealed class Session
    {
        private string lastId, lastMarker;
        internal void Removed() { lastId = lastMarker = null; }
        internal bool NeedsLaunch(Disk disk, bool automatic, bool manual)
        {
            if (disk.State == Media.Empty) Removed();
            if (disk.State != Media.Ready) return false;
            bool changed = disk.Id != lastId || (disk.Marker.Length != 0 &&
                !String.IsNullOrEmpty(lastMarker) && disk.Marker != lastMarker);
            return manual || (automatic && changed);
        }
        internal void Sent(Disk disk) { lastId = disk.Id; lastMarker = disk.Marker; }
    }

    internal static class Hydra
    {
        private const string Prefix = "hydralauncher://run?shop=steam&objectId=";
        internal static string Link(string id)
        {
            string safe = Disk.Number(id);
            if (safe == null) throw new ArgumentException("Invalid game ID.");
            return Prefix + safe;
        }

        internal static bool Installed()
        {
            try
            {
                string value = Registry.GetValue(@"HKEY_CLASSES_ROOT\hydralauncher\shell\open\command",
                    "", null) as string;
                if (String.IsNullOrWhiteSpace(value)) return false;
                value = Environment.ExpandEnvironmentVariables(value.Trim());
                int end = value.StartsWith("\"", StringComparison.Ordinal) ? value.IndexOf('"', 1) : value.IndexOf(' ');
                if (end < 0) end = value.Length;
                string path = value.Substring(0, end).Trim('"');
                string bridge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"Programs\Hydra\Hydra.exe");
                return File.Exists(path) && (!String.Equals(path, bridge, StringComparison.OrdinalIgnoreCase) ||
                    FileVersionInfo.GetVersionInfo(path).FileDescription != "Floppy Game Launcher - Hydra bridge");
            }
            catch (Exception) { return false; }
        }

        internal static void Launch(string id)
        {
            if (!Installed()) throw new InvalidOperationException("The Hydra link handler is unavailable.");
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var info = new ProcessStartInfo(Path.Combine(windows, "explorer.exe"), "\"" + Link(id) + "\"")
                { UseShellExecute = false, WorkingDirectory = windows };
            using (var request = Process.Start(info))
                if (request == null) throw new InvalidOperationException("Windows did not accept the game link.");
        }

        // The volume label can belong to an entirely different game. Use only an
        // exact match from local Hydra download records. No online lookup or login.
        internal static string Title(string id)
        {
            if (Disk.Number(id) == null) return "";
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"hydralauncher-native\logs");
            string token = "[Downloads] steam:" + id + " complete: ";
            foreach (string name in new[] { "info.txt", "info.old.txt", "logs.txt", "logs.old.txt" })
            {
                try
                {
                    using (var f = new FileStream(Path.Combine(folder, name), FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete))
                    using (var reader = new StreamReader(f))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            int start = line.IndexOf(token, StringComparison.Ordinal);
                            if (start < 0) continue;
                            string title = line.Substring(start + token.Length).Trim();
                            if (title.Length > 0 && title.Length <= 180) return title;
                        }
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return "Steam game " + id;
        }
    }

    internal static class Log
    {
        internal static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FloppyGameLauncher");
        internal static readonly string FileName = Path.Combine(Folder, "floppy-autorun.log");
        private static readonly object Sync = new object();

        internal static void Write(string text)
        {
            lock (Sync)
            {
                try
                {
                    Directory.CreateDirectory(Folder);
                    File.AppendAllText(FileName, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff",
                        CultureInfo.InvariantCulture) + "  " + text.Replace('\r', ' ').Replace('\n', ' ') + Environment.NewLine);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal static string Recent()
        {
            try
            {
                using (var file = new FileStream(FileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    bool skip = file.Length > 12000;
                    if (skip) file.Seek(-12000, SeekOrigin.End);
                    using (var reader = new StreamReader(file, Encoding.UTF8))
                    {
                        if (skip) reader.ReadLine();
                        return String.Join("\n\n", reader.ReadToEnd().Split(new[] { '\r', '\n' },
                            StringSplitOptions.RemoveEmptyEntries).Reverse().Take(40));
                    }
                }
            }
            catch (IOException) { return "Log unavailable. Refresh to try again."; }
            catch (UnauthorizedAccessException) { return "Cannot read the log."; }
        }
    }
}
