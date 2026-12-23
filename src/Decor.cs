// 3D models you add on the island. Copies go into a folder that Infinity Deck reads, which puts them on the map, answers and clears the copies.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

static class Decor
{
    public static volatile bool Failed; // "Try again" would repeat your last request, not this
    static string Dir { get { return Path.Combine(Cfg.Data, "models"); } }
    const string Tag =
#if TEST
        "NeuroTasks.AgentTest.Models";
#else
        "NeuroTasks.Agent.Models";
#endif
    // Kinds the map can't read are passed on too, because it explains what to do about them.
    public static bool Is(string f) { return Regex.IsMatch(f, @"\.(glb|gltf|obj|stl|ply|3mf|zip|fbx|blend|dae|3ds|usd[zac]?|step|stp|skp)$", RegexOptions.IgnoreCase); }
    public static void Add(string[] files)
    {
        Task.Run((Action)delegate
        {
            string first = Path.GetFileName(files.First(Is)); bool quiet = Agent.Busy; if (!quiet) Ui.State("working", "Adding " + first);
            Action<bool, string, string> end = delegate(bool ok, string title, string body) { Log.Add("model", title + ". " + body); if (!quiet) Failed = !ok; if (quiet || Agent.Busy) Ui.Notice(title, body); else Ui.Finish(ok ? "done" : "error", title, body); };
            try
            {
                Tidy(); List<string> all = new List<string>(); foreach (string f in files) With(f, all); if (all.Count > 80) throw new Exception("That's too many files at once.");
                if (all.Sum(delegate(string f) { return new FileInfo(f).Length; }) > 400000000) throw new Exception("They are larger than 400 MB together.");
                string id = Guid.NewGuid().ToString("N"), to = Path.Combine(Dir, id); Directory.CreateDirectory(to); foreach (string f in all) { string t = Path.Combine(to, Path.GetFileName(f)); if (!File.Exists(t)) File.Copy(f, t); }
                File.WriteAllText(Path.Combine(Dir, id + ".new"), "", Encoding.ASCII); EventWaitHandle w; if (!EventWaitHandle.TryOpenExisting(Tag, out w)) { end(true, "Ready for the map", "Open Infinity Deck and " + first + " will appear there."); return; } using (w) w.Set();
                string done = Path.Combine(Dir, id + ".done"); for (int i = 0; i < 1300; i++)
                {
                    if (File.Exists(done)) { Map m = Json.Parse(File.ReadAllText(done)); File.Delete(done); end(m.B("ok"), m.S("title"), m.S("note")); return; }
                    if (i == 100 && !quiet && !Agent.Busy) Ui.State("working", "Still adding " + first); Thread.Sleep(100);
                }
                end(false, "The map didn't answer", "Close Infinity Deck and open it again. The model will appear then.");
            }
            catch (Exception e) { end(false, "I couldn't add " + first, e.Message); }
        });
    }
    // A model with the files that belong to it, as long as they lie in the same folder.
    static void With(string f, List<string> all)
    {
        if (!File.Exists(f) || all.Contains(f, StringComparer.OrdinalIgnoreCase)) return; all.Add(f); string x = Path.GetExtension(f).ToLowerInvariant(), dir = Path.GetDirectoryName(Path.GetFullPath(f)); if (x != ".obj" && x != ".mtl" && x != ".gltf" || new FileInfo(f).Length > 300000000) return;
        foreach (string l in File.ReadLines(f).Take(x == ".obj" ? 5000 : int.MaxValue))
        {
            IEnumerable<string> names; if (x == ".gltf") names = Regex.Matches(l, "\"uri\"\\s*:\\s*\"([^\"]{1,300})\"").Cast<Match>().Where(delegate(Match m) { return !m.Groups[1].Value.StartsWith("data:"); }).Select(delegate(Match m) { return Uri.UnescapeDataString(m.Groups[1].Value.Replace("\\/", "/")); });
            else { Match m = Regex.Match(l, x == ".obj" ? @"^\s*mtllib\s+(.+?)\s*$" : @"^\s*map_Kd\s+(.+?)\s*$", RegexOptions.IgnoreCase); if (!m.Success) continue; names = new[] { m.Groups[1].Value, m.Groups[1].Value.Split(' ').Last() }; }
            foreach (string n in names.ToArray()) try { string p = Path.GetFullPath(Path.Combine(dir, n.Replace('/', '\\'))); if (p.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(p, @"\.(mtl|bin|png|jpe?g|webp|bmp|gif)$", RegexOptions.IgnoreCase)) With(p, all); } catch (ArgumentException) { } catch (NotSupportedException) { }
        }
    }
    // Copies that nobody fetched within two days.
    static void Tidy()
    {
        Directory.CreateDirectory(Dir); foreach (string d in Directory.GetDirectories(Dir)) if (Regex.IsMatch(Path.GetFileName(d), "^[0-9a-f]{32}$") && Directory.GetCreationTime(d) < DateTime.Now.AddDays(-2)) try { Directory.Delete(d, true); File.Delete(d + ".new"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        foreach (string f in Directory.GetFiles(Dir, "*.done")) if (File.GetLastWriteTime(f) < DateTime.Now.AddMinutes(-3)) File.Delete(f);
    }
}
