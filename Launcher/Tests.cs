using System;
using System.IO;

namespace Floppy
{
    internal static class Tests
    {
        private static int checks;
        private static void Expect(bool condition, string description)
        {
            if (!condition) throw new Exception(description);
            Console.WriteLine("PASS  " + description);
            checks++;
        }
        public static void Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "FloppyTests-" + Guid.NewGuid().ToString("N"));
            string dir = Path.Combine(root, "things");
            string marker = Path.Combine(dir, "disk.id");
            string first = Path.Combine(root, "123456.txt");
            string second = Path.Combine(dir, "654321.TXT");
            string extra = Path.Combine(root, "99.txt");
            string notes = Path.Combine(root, "notes.txt");
            try
            {
                Expect(Disk.Read(root).State == Media.Empty, "Absent media");
                Directory.CreateDirectory(dir);
                File.SetAttributes(dir, File.GetAttributes(dir) | FileAttributes.Hidden);
                File.WriteAllText(notes, "123456");
                Expect(Disk.Read(root).State == Media.NoId, "Text contents do not select games");
                File.WriteAllText(second, "ignored");
                Expect(Disk.Read(root).Id == "654321", "Hidden things folder fallback");
                File.WriteAllText(first, "");
                Expect(Disk.Read(root).Id == "123456" && !File.Exists(marker), "Root takes priority without changing media");
                Guid diskId = Guid.NewGuid();
                File.WriteAllText(marker, diskId.ToString("N"));
                Disk d = Disk.Read(root);
                Expect(d.Marker == diskId.ToString("N") && d.Id == "123456", "Separate disk marker and game ID");
                File.WriteAllText(extra, "");
                Expect(Disk.Read(root).Multiple && Disk.Read(root).Id == "123456", "Stable selection on ambiguous disk");
                File.Delete(extra);
                File.WriteAllText(marker, "bad marker");
                Expect(Disk.Read(root).Marker == "" && File.ReadAllText(marker) == "bad marker", "Invalid marker stays untouched");
                var session = new Session();
                Expect(!session.NeedsLaunch(d, false, false), "Manual rescan never launches");
                Expect(session.NeedsLaunch(d, true, false), "Insertion starts a session");
                session.Sent(d);
                Expect(!session.NeedsLaunch(d, true, false), "Duplicate arrival suppressed");
                Expect(session.NeedsLaunch(d, true, true), "Hotkey can relaunch");
                Expect(session.NeedsLaunch(d, false, true), "Launch button can relaunch");
                Expect(session.NeedsLaunch(new Disk(Media.Ready,"123456",d.FileName,"another"),true,false),
                    "Same game on a different physical disk");
                Expect(session.NeedsLaunch(new Disk(Media.Ready,"654321"),true,false), "Change of game detected");
                Expect(!session.NeedsLaunch(new Disk(Media.Error), true, true), "Read error blocks launch");
                session.Removed();
                Expect(session.NeedsLaunch(d, true, false), "Reinsertion launches again");
                Expect(Hydra.Link("123456") == "hydralauncher://run?shop=steam&objectId=123456", "Hydra Neo game link");
                foreach (string bad in new[] { "", "0", "000", "-1", "+1", "1.txt", "1 ", " 1", "123&x=y", "2\"",
                    "123456789012345678901", "987\n" })
                {
                    bool rejected = false;
                    try { Hydra.Link(bad); } catch (ArgumentException) { rejected = true; }
                    if (!rejected) throw new Exception("Invalid ID accepted");
                }
                Expect(true, "All twelve invalid links rejected");
                Console.WriteLine(checks + " checks passed.");
            }
            finally
            {
                foreach (string path in new[] { first, second, extra, marker, notes }) File.Delete(path);
                if (Directory.Exists(dir)) Directory.Delete(dir);
                if (Directory.Exists(root)) Directory.Delete(root);
            }
        }
    }
}
