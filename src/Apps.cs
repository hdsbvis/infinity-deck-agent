// Finds, opens, checks and closes programs and games.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;

class AppInfo { public string Name, Id = "", Exe = "", Uri = "", Folder = "", Store = ""; }

static class Fuzzy
{
    public static string Norm(string s) { StringBuilder b = new StringBuilder(); foreach (char c in s.ToLowerInvariant()) if (char.IsLetterOrDigit(c)) b.Append(c); return b.ToString(); }
    // Rough sound of a word, so "fortnight" and "fortnite" come out the same.
    public static string Sound(string s)
    {
        s = Norm(s); s = s.Replace("ight", "ite").Replace("ph", "f").Replace("ck", "k").Replace("wh", "w").Replace("qu", "kw").Replace("x", "ks").Replace("z", "s").Replace("four", "for");
        StringBuilder b = new StringBuilder();
        for (int i = 0; i < s.Length; i++) { char c = s[i]; if (c == 'c') c = i + 1 < s.Length && "eiy".IndexOf(s[i + 1]) >= 0 ? 's' : 'k'; if (c == 'y') c = 'i'; if (b.Length == 0 || b[b.Length - 1] != c) b.Append(c); }
        if (b.Length > 3 && b[b.Length - 1] == 'e') b.Length--; return b.ToString();
    }
    public static int Distance(string a, string b)
    {
        int[,] d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i; for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++) for (int j = 1; j <= b.Length; j++)
            {
                int c = a[i - 1] == b[j - 1] ? 0 : 1; d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + c);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }
    static double Like(string a, string b) { int m = Math.Max(a.Length, b.Length); return m == 0 ? 0 : 1 - (double)Distance(a, b) / m; }
    public static double Score(string said, string name)
    {
        string a = Norm(said), b = Norm(name); if (a == "" || b == "") return 0; if (a == b) return 1;
        double r = Math.Max(Like(a, b), Like(Sound(a), Sound(b)) * .97);
        string[] w = name.Split(new[] { ' ', '-', ':', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
        if (w.Length > 1) // "chrome" for "Google Chrome", "vs code" for "Visual Studio Code"
        {
            for (int i = 0; i < w.Length; i++) for (int n = 1; n <= w.Length - i; n++) { string p = string.Concat(w.Skip(i).Take(n).ToArray()); if (Norm(p).Length < 3) continue; r = Math.Max(r, Math.Max(Like(a, Norm(p)), Like(Sound(a), Sound(p)) * .97) * (n == w.Length ? 1 : .9)); }
            string ini = Norm(string.Concat(w.Select(delegate(string x) { return x.Substring(0, 1); }).ToArray())); if (ini.Length > 1 && (a == ini || w.Length > 2 && a == ini.Substring(0, ini.Length - 1) + Norm(w[w.Length - 1]))) r = Math.Max(r, .9);
        }
        return r;
    }
}

static class Win
{
    public delegate bool Enum(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(Enum e, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int s);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int c);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int t, uint f);
    [DllImport("user32.dll")] static extern void SwitchToThisWindow(IntPtr h, bool alt);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint a, bool i, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int f, StringBuilder s, ref int n);
    public static readonly uint Me = (uint)Process.GetCurrentProcess().Id;
    public class W { public IntPtr H; public uint Pid; public string Title, Path, Class; public bool Min, Away; }
    public static string PathOf(uint pid) { IntPtr h = OpenProcess(0x1000, false, pid); if (h == IntPtr.Zero) return ""; StringBuilder s = new StringBuilder(1024); int n = 1024; bool ok = QueryFullProcessImageName(h, 0, s, ref n); CloseHandle(h); return ok ? s.ToString() : ""; }
    public static uint Pid(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return p; }
    public static string Title(IntPtr h) { StringBuilder s = new StringBuilder(300); GetWindowText(h, s, 300); return s.ToString(); }
    public static string Class(IntPtr h) { StringBuilder s = new StringBuilder(200); GetClassName(h, s, 200); return s.ToString(); }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
    static bool HasContent(IntPtr h) { return FindWindowEx(h, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null) != IntPtr.Zero; }
    public static List<W> All()
    {
        List<W> l = new List<W>();
        EnumWindows(delegate(IntPtr h, IntPtr x)
        {
            int cloak = 0; if (!IsWindowVisible(h) || Title(h) == "" || (GetWindowLong(h, -20) & 0x80) != 0) return true;
            if (DwmGetWindowAttribute(h, 14, out cloak, 4) == 0 && (cloak & ~2) != 0) return true;
            uint pid = Pid(h); if (pid == Me) return true; string c = Class(h); if (cloak == 2 && c == "ApplicationFrameWindow" && !HasContent(h)) return true; if (c == "Progman" || c == "Windows.UI.Core.CoreWindow") return true;
            l.Add(new W { H = h, Pid = pid, Title = Title(h), Path = PathOf(pid), Class = c, Min = IsIconic(h), Away = cloak != 0 }); return true;
        }, IntPtr.Zero);
        return l;
    }
    public static void Focus(IntPtr h) { if (IsIconic(h)) ShowWindowAsync(h, 9); if (!SetForegroundWindow(h) || GetForegroundWindow() != h) SwitchToThisWindow(h, true); }
    public static void Show(IntPtr h, int c) { ShowWindowAsync(h, c); }
    public static void Close(IntPtr h) { PostMessage(h, 0x10, IntPtr.Zero, IntPtr.Zero); }
    public static void Move(IntPtr h, int x, int y, int w, int t) { ShowWindowAsync(h, 9); System.Threading.Thread.Sleep(80); SetWindowPos(h, IntPtr.Zero, x, y, w, t, 0x14); }
}

static class Apps
{
    static List<AppInfo> list; static DateTime at; static readonly object gate = new object();
#if TEST
    public static int FailFirst;
#endif
    public static List<AppInfo> All()
    {
        lock (gate)
        {
            if (list != null && (DateTime.UtcNow - at).TotalMinutes < 3) return list;
            Dictionary<string, AppInfo> d = new Dictionary<string, AppInfo>();
            foreach (AppInfo g in Games()) d[Fuzzy.Norm(g.Name)] = g;
            try
            {
                dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                foreach (dynamic i in sh.NameSpace("shell:AppsFolder").Items())
                {
                    string n = i.Name, id = i.Path; string k = Fuzzy.Norm(n); if (k == "" || Regex.IsMatch(n, "uninstall|readme|release notes|website", RegexOptions.IgnoreCase)) continue;
                    AppInfo a; if (!d.TryGetValue(k, out a)) { a = new AppInfo { Name = n }; d[k] = a; }
                    if (a.Id == "") a.Id = id;
                    if (a.Exe == "") { try { string t = Convert.ToString(i.ExtendedProperty("System.Link.TargetParsingPath")); if (t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(t)) a.Exe = t; } catch { } }
                }
            }
            catch (Exception e) { Log.Add("apps", "Couldn't read the app list: " + e.Message); }
            list = d.Values.ToList(); at = DateTime.UtcNow; return list;
        }
    }
    static IEnumerable<AppInfo> Games()
    {
        List<AppInfo> l = new List<AppInfo>();
        string ep = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
        if (Directory.Exists(ep)) foreach (string f in Directory.GetFiles(ep, "*.item"))
                try
                {
                    Map m = Json.Parse(File.ReadAllText(f)); if (m.S("LaunchExecutable") == "" || m.B("bIsIncompleteInstall")) continue;
                    l.Add(new AppInfo { Name = m.S("DisplayName"), Folder = m.S("InstallLocation").Replace('/', '\\'), Exe = Path.Combine(m.S("InstallLocation"), m.S("LaunchExecutable")).Replace('/', '\\'), Store = "Epic Games", Uri = "com.epicgames.launcher://apps/" + Uri.EscapeDataString(m.S("CatalogNamespace") + ":" + m.S("CatalogItemId") + ":" + m.S("AppName")) + "?action=launch&silent=true" });
                }
                catch { }
        try
        {
            string st = Convert.ToString(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", "")).Replace('/', '\\');
            string lib = Path.Combine(st, @"steamapps\libraryfolders.vdf"); List<string> roots = new List<string>();
            if (st != "" && File.Exists(lib)) foreach (Match m in Regex.Matches(File.ReadAllText(lib), "\"path\"\\s+\"([^\"]+)\"")) roots.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
            foreach (string r in roots.Distinct(StringComparer.OrdinalIgnoreCase)) if (Directory.Exists(Path.Combine(r, "steamapps"))) foreach (string f in Directory.GetFiles(Path.Combine(r, "steamapps"), "appmanifest_*.acf"))
                    {
                        string t = File.ReadAllText(f); Match id = Regex.Match(t, "\"appid\"\\s+\"(\\d+)\""), n = Regex.Match(t, "\"name\"\\s+\"([^\"]+)\""), dir = Regex.Match(t, "\"installdir\"\\s+\"([^\"]+)\"");
                        if (!id.Success || !n.Success || n.Groups[1].Value.StartsWith("Steamworks")) continue;
                        l.Add(new AppInfo { Name = n.Groups[1].Value, Store = "Steam", Uri = "steam://rungameid/" + id.Groups[1].Value, Folder = Path.Combine(r, "steamapps", "common", dir.Groups[1].Value) });
                    }
        }
        catch { }
        return l;
    }
    public static List<KeyValuePair<double, AppInfo>> Find(string said)
    {
        string learned = Cfg.Get("name:" + Fuzzy.Norm(said), "");
        return All().Select(delegate(AppInfo a) { return new KeyValuePair<double, AppInfo>(a.Name == learned ? 2 : Fuzzy.Score(said, a.Name), a); }).OrderByDescending(delegate(KeyValuePair<double, AppInfo> x) { return x.Key; }).Take(6).ToList();
    }
    // Certain -> the app. Several plausible -> asks one short question. Nothing close -> null.
    public static AppInfo Pick(string said)
    {
        List<KeyValuePair<double, AppInfo>> f = Find(said); if (f.Count == 0 || f[0].Key < .62) return null;
        List<KeyValuePair<double, AppInfo>> near = f.Where(delegate(KeyValuePair<double, AppInfo> x) { return x.Key >= .62 && x.Key > f[0].Key - .1; }).Take(4).ToList();
        if (f[0].Key >= .97 && (near.Count < 2 || near[1].Key < f[0].Key) || f[0].Key >= .8 && near.Count == 1) return f[0].Value;
        string got = Ui.Choose(near.Count == 1 ? "Did you mean this?" : "Which one do you mean?", near.Select(delegate(KeyValuePair<double, AppInfo> x) { return x.Value.Name; }).ToArray());
        if (got == null) return null;
        Cfg.Set("name:" + Fuzzy.Norm(said), got); return near.First(delegate(KeyValuePair<double, AppInfo> x) { return x.Value.Name == got; }).Value;
    }
    static bool Under(string p, string dir) { return dir != "" && p.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }
    static readonly string[] shared = { "chrome_proxy.exe", "explorer.exe", "cmd.exe", "powershell.exe", "update.exe", "msedge_proxy.exe", "javaw.exe", "python.exe", "pythonw.exe", "rundll32.exe", "mmc.exe", "control.exe" };
    // The app's own window, or null.
    public static Win.W Window(AppInfo a)
    {
        List<Win.W> all = Win.All(); string exe = a.Exe == "" ? "" : Path.GetFileName(a.Exe).ToLowerInvariant(); bool vague = shared.Contains(exe);
        foreach (Win.W w in all) if (Under(w.Path, a.Folder) || exe != "" && !vague && string.Equals(w.Path, a.Exe, StringComparison.OrdinalIgnoreCase)) return w;
        string pack = a.Id.Contains("!") ? a.Id.Substring(0, a.Id.IndexOf('_') < 0 ? a.Id.IndexOf('!') : a.Id.IndexOf('_')) : "";
        if (pack != "") foreach (Win.W w in all) if (w.Path.IndexOf("\\WindowsApps\\" + pack + "_", StringComparison.OrdinalIgnoreCase) >= 0) return w;
        if (exe != "" && !vague) foreach (Win.W w in all) if (Path.GetFileName(w.Path).ToLowerInvariant() == exe) return w;
        if (a.Name == "File Explorer") return all.FirstOrDefault(delegate(Win.W w) { return w.Class == "CabinetWClass"; });
        if (exe == "" || vague) foreach (Win.W w in all) if (Fuzzy.Norm(w.Title) == Fuzzy.Norm(a.Name) || w.Title.EndsWith(" - " + a.Name, StringComparison.OrdinalIgnoreCase) || w.Class == "ApplicationFrameWindow" && w.Title == a.Name) return w;
        return null;
    }
    static bool Process1(AppInfo a)
    {
        string exe = a.Exe == "" ? "" : Path.GetFileName(a.Exe).ToLowerInvariant(); if (a.Folder == "" && (exe == "" || shared.Contains(exe))) return false;
        foreach (Process p in Process.GetProcesses()) { try { if (p.Id < 8) continue; string f = Win.PathOf((uint)p.Id); if (f != "" && (Under(f, a.Folder) && !Regex.IsMatch(f, "crash|setup|redist|prereq", RegexOptions.IgnoreCase) || exe != "" && string.Equals(f, a.Exe, StringComparison.OrdinalIgnoreCase))) return true; } catch { } finally { p.Dispose(); } }
        return false;
    }
    static void Start(string f, string args) { ProcessStartInfo i = new ProcessStartInfo(f, args) { UseShellExecute = true }; string d = null; try { if (Path.IsPathRooted(f)) d = Path.GetDirectoryName(f); } catch { } if (d != null) i.WorkingDirectory = d; using (Process p = Process.Start(i)) { } }
    static string Shortcut(AppInfo a)
    {
        foreach (Environment.SpecialFolder s in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
            try { foreach (string f in Directory.GetFiles(Environment.GetFolderPath(s), "*.*", s == Environment.SpecialFolder.DesktopDirectory || s == Environment.SpecialFolder.CommonDesktopDirectory ? SearchOption.TopDirectoryOnly : SearchOption.AllDirectories)) if (Regex.IsMatch(f, @"\.(lnk|url|appref-ms)$", RegexOptions.IgnoreCase) && Fuzzy.Norm(Path.GetFileNameWithoutExtension(f)) == Fuzzy.Norm(a.Name)) return f; } catch { }
        return null;
    }
    static bool StartOpen() { return Regex.IsMatch(Path.GetFileName(Win.PathOf(Win.Pid(Win.GetForegroundWindow()))), "^(SearchHost|StartMenuExperienceHost|SearchApp)\\.exe$", RegexOptions.IgnoreCase); }
    [ComImport, Guid("2e941141-7f97-4756-ba1d-9decde894a3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IActivate { [PreserveSig] int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.LPWStr)] string args, int opt, out uint pid); }
    static void Activate(string id)
    {
        uint pid; int r = ((IActivate)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")))).ActivateApplication(id, null, 0, out pid);
        if (r < 0) throw new Exception("Windows refused (0x" + r.ToString("X8") + ")");
    }
    static void ByStartMenu(AppInfo a)
    {
        Input.Keys("win", true); Stop.Sleep(700);
        if (!StartOpen()) throw new Exception("the Start menu didn't open"); // never type into anything else
        Input.Type(a.Name); Stop.Sleep(1600); if (!StartOpen()) throw new Exception("the Start menu closed again");
        // Press Enter only when Windows' best match really is this app.
        bool right = false; IntPtr h = Win.GetForegroundWindow();
        try { AutomationElement r = AutomationElement.FromHandle(h); foreach (AutomationElement e in r.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem))) { string n = e.Current.Name; right = Fuzzy.Norm(n).StartsWith(Fuzzy.Norm(a.Name)); break; } } catch { }
        if (!right) { Input.Keys("escape", true); throw new Exception("Windows search didn't show it"); }
        Input.Keys("enter", true);
    }
    // Opens an app, trying the most reliable way first, and only reports success once its window or process is there.
    public static string Open(AppInfo a)
    {
        Win.W w = Window(a); if (w != null) { Win.Focus(w.H); Log.Add("open", a.Name + " was already open"); return a.Name + " was already open, so I switched to it."; }
        List<string> names = new List<string>(); List<Action> ways = new List<Action>(); bool game = a.Uri != "";
        // A launcher game started directly usually refuses to run, so its launcher link goes first.
        if (game) { names.Add("the " + a.Store + " link"); ways.Add(delegate { Start(a.Uri, ""); }); }
        if (a.Exe != "" && File.Exists(a.Exe)) { names.Add("a direct launch"); ways.Add(delegate { Start(a.Exe, ""); }); }
        if (a.Exe == "" && a.Id.Contains("!")) { names.Add("a direct launch"); ways.Add(delegate { Activate(a.Id); }); }
        if (a.Id != "") { names.Add("its Start menu entry"); ways.Add(delegate { Start("explorer.exe", "shell:AppsFolder\\" + a.Id); }); }
        names.Add("a search for its shortcut"); ways.Add(delegate { string s = Shortcut(a); if (s == null) throw new Exception("no shortcut found"); Start(s, ""); });
        names.Add("typing it into Windows search"); ways.Add(delegate { ByStartMenu(a); });
        List<string> why = new List<string>(); bool was = Process1(a);
        for (int i = 0; i < ways.Count; i++)
        {
            Gate.Check(); if (Window(a) != null) break; // an earlier try worked after all
            if (i > 0 && !was && Process1(a)) { if (Wait(a, 25)) break; return a.Name + " has started, but it hasn't shown a window yet."; }
            try
            {
#if TEST
                if (i < FailFirst) throw new Exception("forced to fail for the test");
#endif
                ways[i](); Log.Add("open", a.Name + " using " + names[i]);
                if (Wait(a, game ? 60 : 12)) { return "Opened " + a.Name + (why.Count > 0 ? " using " + names[i] + ". Earlier tries: " + string.Join("; ", why.ToArray()) + "." : "."); }
                if (!was && Process1(a)) return a.Name + " has started, but it hasn't shown a window yet.";
                why.Add(names[i] + ": it never appeared");
            }
            catch (StoppedException) { throw; }
            catch (Exception e) { why.Add(names[i] + ": " + e.Message); }
            Log.Add("open", "Failed: " + a.Name + ", " + why[why.Count - 1]);
        }
        if (Window(a) != null) return "Opened " + a.Name + ".";
        throw new Exception(a.Name + " didn't open. Tried " + string.Join("; ", why.ToArray()) + ".");
    }
    static bool Wait(AppInfo a, int seconds) { for (int i = 0; i < seconds * 4; i++) { if (Window(a) != null) return true; Stop.Sleep(250); } return false; }
    public static List<Win.W> Match(string said)
    {
        AppInfo a = Find(said).Where(delegate(KeyValuePair<double, AppInfo> x) { return x.Key >= .8; }).Select(delegate(KeyValuePair<double, AppInfo> x) { return x.Value; }).FirstOrDefault(delegate(AppInfo x) { return Window(x) != null; });
        List<Win.W> all = Win.All();
        if (a != null) { Win.W f = Window(a); return all.Where(delegate(Win.W w) { return w.H == f.H || w.Pid == f.Pid && w.Class == f.Class; }).ToList(); }
        return all.Where(delegate(Win.W w) { return Fuzzy.Score(said, w.Title) >= .85 || Fuzzy.Score(said, Path.GetFileNameWithoutExtension(w.Path)) >= .85; }).ToList();
    }
    public static string CloseApp(string said)
    {
        List<Win.W> l = Match(said); if (l.Count == 0) throw new Exception("No open window matches \"" + said + "\".");
        if (l.Select(delegate(Win.W w) { return w.Path.ToLowerInvariant(); }).Distinct().Count() > 1)
        {
            string got = Ui.Choose("Which one should I close?", l.Take(5).Select(delegate(Win.W w) { return w.Title; }).ToArray()); if (got == null) return "Nothing was closed."; l = l.Where(delegate(Win.W w) { return w.Title == got; }).ToList();
        }
        foreach (Win.W w in l) Win.Close(w.H);
        Log.Add("close", string.Join("; ", l.Select(delegate(Win.W w) { return w.Title; }).ToArray()));
        for (int i = 0; i < 24; i++) { if (l.All(delegate(Win.W w) { return !Win.IsWindow(w.H) || Win.All().All(delegate(Win.W x) { return x.H != w.H || x.Away && !w.Away; }); })) return "Closed " + l[0].Title + "."; Stop.Sleep(250); }
        return l[0].Title + " is still open. It may be asking whether to save.";
    }
}

static class Input
{
    [StructLayout(LayoutKind.Sequential)] struct IN { public int type; public U u; }
    [StructLayout(LayoutKind.Explicit)] struct U { [FieldOffset(0)] public MO m; [FieldOffset(0)] public KE k; }
    [StructLayout(LayoutKind.Sequential)] struct MO { public int x, y; public int data; public uint flags, time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct KE { public ushort vk, scan; public uint flags, time; public UIntPtr extra; }
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, IN[] i, int size);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point p);
    [DllImport("user32.dll")] static extern short VkKeyScan(char c);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint f);
    static readonly UIntPtr Mine = new UIntPtr(0x4E545357); // same mark as Infinity Deck, so its Windows-key setting ignores these
    static readonly List<ushort> held = new List<ushort>();
    static readonly Dictionary<string, ushort> names = new Dictionary<string, ushort> { {"ctrl",0x11},{"control",0x11},{"shift",0x10},{"alt",0x12},{"win",0x5B},{"enter",0x0D},{"return",0x0D},{"escape",0x1B},{"esc",0x1B},{"tab",9},{"space",0x20},{"backspace",8},{"delete",0x2E},{"home",0x24},{"end",0x23},{"pageup",0x21},{"pagedown",0x22},{"left",0x25},{"up",0x26},{"right",0x27},{"down",0x28},{"playpause",0xB3},{"nexttrack",0xB0},{"previoustrack",0xB1},{"volumeup",0xAF},{"volumedown",0xAE},{"mute",0xAD} };
    static void Real()
    {
#if TEST
        throw new Exception("simulated input is off in tests");
#endif
    }
    static void Send(ushort vk, ushort scan, uint flags) { Real(); IN[] a = new IN[1]; a[0].type = 1; a[0].u.k.vk = vk; a[0].u.k.scan = scan; a[0].u.k.flags = flags; a[0].u.k.extra = Mine; if (SendInput(1, a, Marshal.SizeOf(typeof(IN))) == 0) throw new Exception("Windows blocked the key press. The program in front may be running as administrator."); }
    static void Down(ushort v) { lock (held) held.Add(v); Send(v, 0, v >= 0x21 && v <= 0x2E || v == 0x5B || v >= 0xAD && v <= 0xB3 ? 1u : 0); }
    static void Up(ushort v) { Send(v, 0, v >= 0x21 && v <= 0x2E || v == 0x5B || v >= 0xAD && v <= 0xB3 ? 3u : 2u); lock (held) held.Remove(v); }
    public static void Release() { ushort[] a; lock (held) { a = held.ToArray(); held.Clear(); } foreach (ushort v in a) try { Send(v, 0, 2); } catch { } }
    static void Allowed(IntPtr h)
    {
        uint pid = Win.Pid(h); if (pid == Win.Me) throw new Exception("I can't press my own buttons.");
        string p = Win.PathOf(pid);
        if (Regex.IsMatch(p, @"\\steamapps\\common\\|\\Fortnite\\|\\Roblox\\Versions\\|\\Riot Games\\|EasyAntiCheat|BattlEye", RegexOptions.IgnoreCase) || Apps.All().Any(delegate(AppInfo a) { return a.Folder != "" && p.StartsWith(a.Folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase) && !a.Folder.Contains("UE_"); })) throw new Exception("I don't send mouse or keyboard input to games, because anti-cheat can ban the account.");
        if (Regex.IsMatch(Path.GetFileName(p), @"^(neurotasks|infinity ?deck)", RegexOptions.IgnoreCase)) throw new Exception("I can't change my own settings. Please do that yourself" + (Cfg.Deck ? " in Infinity Deck." : "."));
        if (Path.GetFileName(p).ToLowerInvariant() == "claude.exe") throw new Exception("I don't press buttons in Claude.");
    }
    public static void Keys(string combo, bool trusted)
    {
        Stop.Check(); IntPtr f = Win.GetForegroundWindow(); string c = combo.ToLowerInvariant().Replace(" ", "");
        bool media = Regex.IsMatch(c, "^(playpause|nexttrack|previoustrack|volumeup|volumedown|mute)$");
        if (!media && !trusted) { Allowed(f); Ask1(c, f); }
        List<ushort> v = new List<ushort>();
        foreach (string s in c.Split('+')) { ushort k; if (names.TryGetValue(s, out k)) v.Add(k); else if (Regex.IsMatch(s, "^f([1-9]|1[0-2])$")) v.Add((ushort)(0x6F + int.Parse(s.Substring(1)))); else if (s.Length == 1) v.Add((ushort)(VkKeyScan(s[0]) & 0xFF)); else throw new Exception("Unknown key: " + s); }
        try { foreach (ushort k in v) Down(k); System.Threading.Thread.Sleep(20); } finally { v.Reverse(); foreach (ushort k in v) try { Up(k); } catch { } }
        Log.Add("keys", combo);
    }
    // Moving around, copying, new tabs and search are free. Anything that could send, delete or confirm is asked about.
    static void Ask1(string c, IntPtr f)
    {
        if (Regex.IsMatch(c, @"^((shift\+)?(tab|left|right|up|down|home|end|pageup|pagedown)|escape|esc|ctrl\+(a|c|f|t|l|z|y|tab|home|end|left|right)|alt\+(left|right|tab)|f5|win)$")) { if (!Panel(f) || c == "escape" || c == "esc") return; }
        if (c == "enter" || c == "return") { try { AutomationElement e = AutomationElement.FocusedElement; if (e.Current.ControlType == ControlType.Edit && Regex.IsMatch(e.Current.Name + " " + e.Current.AutomationId, "address|search|adress|suche|such", RegexOptions.IgnoreCase)) return; } catch { } }
        Gate.Ask(Money(f, Focused()) || Panel(f) ? "always" : "send", "Press " + c.Replace("+", " + ") + "?", "In the window \"" + Win.Title(f) + "\". This key can confirm, send or delete something, so I'm checking first.", Focused(), "Press it", "Don't press");
        Win.Focus(f); System.Threading.Thread.Sleep(150); if (Win.GetForegroundWindow() != f) throw new Exception("That window is no longer in front, so I pressed nothing.");
    }
    // Anything about paying always asks, whatever the settings say.
    static bool Money(IntPtr h, string what) { return Regex.IsMatch(what + " " + Win.Title(h), @"\b(buy|purchase|pay|payment|paypal|checkout|order now|place order|donate|transfer|withdraw|deposit|bank|trade|sell|bid|subscribe|kaufen|bezahlen|zahlen|zahlung|bestellen|kasse|überweis\w*|abonnieren|spenden|acheter|payer|comprar|pagar)\b", RegexOptions.IgnoreCase); }
    static string Focused() { try { AutomationElement e = AutomationElement.FocusedElement; string v = ""; object p; if (!e.Current.IsPassword && e.TryGetCurrentPattern(ValuePattern.Pattern, out p)) v = ((ValuePattern)p).Current.Value; if (v.Length > 1500) v = v.Substring(0, 1500) + "..."; return Kind(e) + " \"" + e.Current.Name + "\"" + (v == "" ? "" : "\n" + v); } catch { return ""; } }
    static bool Panel(IntPtr f) { return Regex.IsMatch(Path.GetFileName(Win.PathOf(Win.Pid(f))) + "|" + Win.Title(f), "systemsettings|regedit|mmc\\.exe|control\\.exe|^taskmgr|SecHealth|\\|Settings$|consent", RegexOptions.IgnoreCase); }
    static string Kind(AutomationElement e) { return e.Current.ControlType.ProgrammaticName.Replace("ControlType.", ""); }
    public static void Type(string text)
    {
        foreach (char c in text) { Stop.Check(); if (c == '\r') continue; Send(0, c, 4); Send(0, c, 6); System.Threading.Thread.Sleep(4); }
    }
    public static string TypeInto(string text)
    {
        IntPtr f = Win.GetForegroundWindow(); Allowed(f);
        try { if (AutomationElement.FocusedElement.Current.IsPassword) throw new InvalidOperationException("I don't type into password boxes. Please type that yourself."); } catch (InvalidOperationException) { throw; } catch { }
        if (Regex.IsMatch(text, @"\b(?:\d[ -]?){13,19}\b")) throw new Exception("That looks like a card or account number. Please type it yourself.");
        bool shell = Regex.IsMatch(Path.GetFileName(Win.PathOf(Win.Pid(f))), "^(cmd|powershell|pwsh|windowsterminal|openconsole|conhost|wt|bash|mintty|regedit)", RegexOptions.IgnoreCase);
        if (text.IndexOf('\n') >= 0 || shell || Panel(f)) { Gate.Ask(shell || Panel(f) ? "commands|always" : "send", "Type this text?", "Into the window \"" + Win.Title(f) + "\". " + (shell ? "Text in a terminal can run commands." : "It contains line breaks, which can send or confirm."), text, "Type it", "Don't type"); Win.Focus(f); System.Threading.Thread.Sleep(150); }
        if (Win.GetForegroundWindow() != f) throw new Exception("Another window came to the front, so I typed nothing.");
        Type(text.Replace("\r\n", "\n").Replace('\n', '\r')); Log.Add("type", "Typed " + text.Length + " characters into " + Win.Title(f)); return "Typed into " + Win.Title(f) + ".";
    }
    static readonly Regex safe = new Regex(@"^(back|forward|refresh|reload|minimi[sz]e|maximi[sz]e|restore|search|find|home|menu|more|expand|collapse|show more|show less|next page|previous page|play|pause|next|previous|new tab|zoom in|zoom out|scroll.*|page \d+)$", RegexOptions.IgnoreCase);
    static readonly Regex risky = new Regex(@"send|post|publish|submit|buy|purchase|pay|order|checkout|subscribe|delete|remove|uninstall|install|confirm|accept|agree|allow|sign|log ?out|transfer|donate|book|reserve|share|reply|comment|like|follow|join|unfollow|block|report|download|update|save|apply|reset|format|erase|disable|enable|turn|yes|ok", RegexOptions.IgnoreCase);
    public static string Click(int x, int y, string button, bool twice)
    {
        Stop.Check(); System.Drawing.Point pt = new System.Drawing.Point(x, y); IntPtr h = GetAncestor(WindowFromPoint(pt), 2); Allowed(h);
        string name = "", kind = ""; try { AutomationElement e = AutomationElement.FromPoint(new System.Windows.Point(x, y)); name = e.Current.Name; kind = Kind(e); } catch { }
        bool free = !Panel(h) && button != "right" && (kind == "Edit" || kind == "Document" || kind == "Tab" || kind == "TabItem" || kind == "ScrollBar" || (kind == "Button" && safe.IsMatch(name.Trim())) || ((kind == "Hyperlink" || kind == "ListItem" || kind == "TreeItem" || kind == "DataItem") && name != "" && !risky.IsMatch(name) && !twice)) || button == "right" && !Panel(h);
        if (kind == "Document" && risky.IsMatch(name)) free = free && Win.Title(h).Contains(name);
        if (!free)
        {
            Gate.Ask(kind == "" || Panel(h) || Money(h, name) ? "always" : "send", "Click " + (name == "" ? "here" : "\"" + (name.Length > 40 ? name.Substring(0, 40) + "..." : name) + "\"") + "?", "In the window \"" + Win.Title(h) + "\".", (kind == "" ? "An item I can't identify" : kind) + (name == "" ? "" : ": " + name) + "\nPosition " + x + ", " + y, "Click it", "Don't click");
            Win.Focus(h); System.Threading.Thread.Sleep(200); if (GetAncestor(WindowFromPoint(pt), 2) != h) throw new Exception("Something else is there now, so I didn't click.");
            string now = ""; try { now = AutomationElement.FromPoint(new System.Windows.Point(x, y)).Current.Name; } catch { } if (now != name) throw new Exception("The item under the pointer changed, so I didn't click.");
        }
        Real(); SetCursorPos(x, y); System.Threading.Thread.Sleep(30); uint d = button == "right" ? 8u : 2u, u = button == "right" ? 16u : 4u;
        for (int i = 0; i < (twice ? 2 : 1); i++) { Mouse(d, 0); Mouse(u, 0); System.Threading.Thread.Sleep(40); }
        Log.Add("click", kind + " " + name + " in " + Win.Title(h)); return "Clicked " + kind + " \"" + name + "\" in " + Win.Title(h) + ".";
    }
    static void Mouse(uint f, int data) { Real(); IN[] a = new IN[1]; a[0].u.m.flags = f; a[0].u.m.data = data; a[0].u.m.extra = Mine; SendInput(1, a, Marshal.SizeOf(typeof(IN))); }
    public static void Scroll(int n) { Stop.Check(); Allowed(Win.GetForegroundWindow()); Mouse(0x800, n * -120); }
}
