using System.Threading.Tasks;
// Shared pieces: settings, action log, emergency stop, approvals and undo.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

class Map : Dictionary<string, object>
{
    public Map() { }
    public Map(IDictionary<string, object> d) : base(d) { }
    public string S(string k) { object v; return TryGetValue(k, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : ""; }
    public int I(string k, int d) { object v; try { return TryGetValue(k, out v) && v != null ? Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture) : d; } catch { return d; } }
    public bool B(string k) { object v; return TryGetValue(k, out v) && v is bool && (bool)v; }
    public Map M(string k) { object v; TryGetValue(k, out v); return Json.AsMap(v); }
    public object[] A(string k)
    {
        object v; TryGetValue(k, out v);
        object[] a = v as object[]; if (a != null) return a;
        System.Collections.ArrayList l = v as System.Collections.ArrayList;
        return l != null ? l.ToArray() : new object[0];
    }
}

static class Json
{
    static JavaScriptSerializer New() { JavaScriptSerializer j = new JavaScriptSerializer(); j.MaxJsonLength = int.MaxValue; j.RecursionLimit = 200; return j; }
    public static Map AsMap(object o) { IDictionary<string, object> d = o as IDictionary<string, object>; return d == null ? new Map() : new Map(d); }
    public static Map Parse(string s) { return AsMap(New().DeserializeObject(s)); }
    public static string Write(object o) { return New().Serialize(o); }
}

static class Cfg
{
#if TEST
    public static readonly string Data = Path.Combine(Path.GetTempPath(), "NeuroTasksAgentTest");
    public static readonly string Projects = Path.Combine(Data, "Projects");
#else
    public static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeuroTasks", "agent");
    public static readonly string Projects = Where();
    static string Where() { string d = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), old = Path.Combine(d, "NeuroTasks Projects"); return Directory.Exists(old) ? old : Path.Combine(d, "Infinity Deck Projects"); } // the folder keeps its old name if you already have one
#endif
    // The agent also works on its own. Building objects and adding 3D models need Infinity Deck's map, and its settings page.
#if TEST
    public static readonly bool Deck = Environment.GetEnvironmentVariable("NT_ALONE") == null;
#else
    public static readonly bool Deck = Directory.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui", "scenery"));
#endif
    static readonly string[] all = { "theme=mint", "size=1", "side=center", "screen=follow", "calm=0", "mute=0", "voice=", "speed=1", "volume=100", "mic=", "language=", "pause=1.1", "model=claude-opus-5-6", "effort=low", "about=", "talk=Ctrl+Shift+Space", "stop=Ctrl+Alt+Backspace", "key_type=", "key_mute=", "voice_ready=1", "voice_ok=1", "followup=1", "peek=1", "interrupt=talk", "perm_commands=ask", "perm_files=ask", "perm_delete=ask", "perm_software=ask", "perm_send=ask", "perm_private=ask", "perm_open=ask", "perm_admin=ask", "perm_power=ask" };
    // Writes every setting that isn't there yet, so you can see what you can change. Returns the file.
    public static string Fill()
    {
        lock (gate) Turn(delegate { Read(); foreach (string x in all) { int i = x.IndexOf('='); if (!m.ContainsKey(x.Substring(0, i))) m[x.Substring(0, i)] = x.Substring(i + 1); } File.WriteAllText(F, Json.Write(m).Replace("\",\"", "\",\r\n\"")); }); return F;
    }
    static readonly object gate = new object();
    static Map m = new Map();
    static string F { get { return Path.Combine(Data, "settings.json"); } }
    // Infinity Deck writes this file too, so both sides take turns and merge.
    static void Turn(Action a)
    {
        using (Mutex x = new Mutex(false, "NeuroTasks.AgentSettings"))
        {
            bool got; try { got = x.WaitOne(2000); } catch (AbandonedMutexException) { got = true; }
            try { a(); } finally { if (got) x.ReleaseMutex(); }
        }
    }
    static void Read() { if (!File.Exists(F)) { m = new Map(); return; } try { m = Json.Parse(File.ReadAllText(F)); } catch { } }
    public static void Load() { Directory.CreateDirectory(Data); lock (gate) Turn(Read); }
    public static double Num(string k, double d, double lo, double hi) { double v; return double.TryParse(Get(k, ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? Math.Max(lo, Math.Min(hi, v)) : d; }
    public static string Get(string k, string d) { lock (gate) { string v = m.S(k); return v == "" ? d : v; } }
    public static bool On(string k, bool d) { return Get(k, d ? "1" : "0") == "1"; }
    public static void Set(string k, string v)
    {
        lock (gate) Turn(delegate { Read(); m[k] = v; try { File.WriteAllText(F, Json.Write(m)); } catch { } });
    }
}

static class Log
{
    static readonly object gate = new object();
    public static string File1 { get { return Path.Combine(Cfg.Data, "actions.jsonl"); } }
    static readonly Regex secret = new Regex(@"(sk-[\w-]{12,}|gh[pousr]_\w{20,}|AKIA\w{12,}|eyJ[\w-]{10,}\.[\w-]+\.[\w-]+|(?<=(?:password|passwd|pwd|token|secret|api[_-]?key)[""']?\s*[:= ]\s*[""']?)[^\s""']{4,})", RegexOptions.IgnoreCase);
    public static string Clean(string s) { return s == null ? "" : secret.Replace(s, "[hidden]"); }
    public static void Add(string kind, string text)
    {
        Map m = new Map(); m["time"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"); m["kind"] = kind; m["text"] = Clean(text.Length > 4000 ? text.Substring(0, 4000) + "..." : text);
        lock (gate)
        {
            try
            {
                FileInfo f = new FileInfo(File1);
                if (f.Exists && f.Length > 8000000) { string old = File1 + ".old"; File.Delete(old); File.Move(File1, old); }
                File.AppendAllText(File1, Json.Write(m) + "\r\n", Encoding.UTF8);
            }
            catch { }
        }
    }
}

class StoppedException : Exception { public StoppedException() : base("Stopped by the user.") { } }

// One switch that everything long-running watches. Halt() is called straight from the hotkey thread.
static class Stop
{
    static CancellationTokenSource cts = new CancellationTokenSource();
    public static event Action Halted;
    public static CancellationToken Token { get { return cts.Token; } }
    public static void Reset() { if (cts.IsCancellationRequested) cts = new CancellationTokenSource(); }
    public static void Check() { if (cts.IsCancellationRequested) throw new StoppedException(); }
    public static void Sleep(int ms) { if (cts.Token.WaitHandle.WaitOne(ms)) throw new StoppedException(); }
    public static void Halt()
    {
        cts.Cancel();
        Job.KillAll();
        Input.Release();
        Action h = Halted; if (h != null) h();
        Log.Add("stop", "Emergency stop");
    }
}

// Child programs live in a Windows job, so they and everything they started end together.
class Job
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string n);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr j, int c, ref LIMITS l, int len);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);
    [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr j, uint code);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [StructLayout(LayoutKind.Sequential)]
    struct LIMITS
    {
        public long a, b; public uint flags; public UIntPtr min, max; public uint active; public UIntPtr aff; public uint pri, sched;
        public ulong r, w, o, rt, wt, ot; public UIntPtr pm, jm, ppm, pjm;
    }
    static readonly List<Job> live = new List<Job>();
    IntPtr h; readonly bool stops;
    public Job(bool endsOnStop) : this(endsOnStop, true) { }
    // diesWithUs: Windows also ends the programs when the agent itself goes away.
    public Job(bool endsOnStop, bool diesWithUs)
    {
        stops = endsOnStop;
        h = CreateJobObject(IntPtr.Zero, null);
        LIMITS l = new LIMITS(); l.flags = diesWithUs ? 0x2000u : 0;
        SetInformationJobObject(h, 9, ref l, Marshal.SizeOf(typeof(LIMITS)));
        lock (live) live.Add(this);
    }
    public void Add(Process p) { try { AssignProcessToJobObject(h, p.Handle); } catch { } }
    public void Kill()
    {
        lock (live) { live.Remove(this); if (h != IntPtr.Zero) { TerminateJobObject(h, 1); CloseHandle(h); h = IntPtr.Zero; } }
    }
    public static void KillAll()
    {
        Job[] a; lock (live) a = live.ToArray();
        foreach (Job j in a) if (j.stops) j.Kill();
    }
}

class Approval
{
    public string Title, Body, Detail, Yes = "Allow", No = "Don't allow";
    public readonly ManualResetEvent Done = new ManualResetEvent(false);
    public int Hearing; public bool Allowed, ByVoice, Spoken; public string Said;
    public void Answer(bool yes) { if (Done.WaitOne(0)) return; Allowed = yes; Done.Set(); }
}

// What you allow, per kind of action: "ask" (the default), "notify" (does it and shows you) or "auto" (just does it).
static class Allow
{
    static int Rank(string v) { return v == "auto" ? 0 : v == "notify" ? 1 : 2; }
    // kinds: one or more, separated by |. The strictest one counts. "always" can't be loosened.
    public static string Mode(string kinds)
    {
        int r = 0; foreach (string k in kinds.Split('|')) r = Math.Max(r, k == "always" ? 2 : Rank(Cfg.Get("perm_" + k, "ask"))); return r == 0 ? "auto" : r == 1 ? "notify" : "ask";
    }
    static readonly RegexOptions I = RegexOptions.IgnoreCase;
    static readonly Regex always = new Regex(@"\b(format(?!-(list|table|wide|custom)\b)|format-volume|diskpart|clear-disk|initialize-disk|remove-partition|bcdedit|vssadmin|wbadmin|cipher|reg(\.exe)?\s+(delete|add|import)|(set|add|remove)-mppreference|netsh|\w+-netfirewall\w*|takeown|icacls|set-acl|set-executionpolicy|schtasks|register-scheduledtask|new-service|set-service|sc(\.exe)?\s+(config|create|delete|stop)|net(\.exe)?\s+(user|localgroup|stop)|\w+-local(user|group\w*)|invoke-expression|iex|downloadstring|downloadfile|frombase64string|start-bitstransfer|certutil|mshta|rundll32|regsvr32|wscript|cscript|cmdkey|vaultcmd|disable-(?!interactivity\b)\w+)\b|-e(nc?|ncodedcommand)?\s+[A-Za-z0-9+/=]{20,}|\bHK(LM|CU|CR|U):|HKEY_|CurrentVersion\\Run|\\Startup\b|\$profile\b", I);
    // This program and its settings: changing them always needs a click, only looking at them doesn't.
    static readonly Regex own = new Regex(@"NeuroTasks(?! Projects|AgentTest)|Infinity ?Deck(?! Projects)|perm_\w+", I);
    static readonly Regex looks = new Regex(@"^(get-(content|childitem|item|process|filehash|date|ciminstance)|select-(object|string)|(where|sort|measure|group)-object|format-(list|table)|out-string|test-path|resolve-path|join-path|split-path|convertfrom-json|write-output|get-(winevent|itemproperty|location|member|unique|command)|compare-object|convertto-json|out-null|start-sleep|select|where|\?|sort|measure|gc|gci|gi|gps|ls|dir|cat|type|echo|ft|fl|if|else)$", I);
    // Code inside a "text $(...)" has to pass the same test.
    static bool Inside(string t)
    {
        for (int i = t.IndexOf("$("); i >= 0; i = t.IndexOf("$(", i))
        {
            int n = 0, e = i + 1; for (; e < t.Length; e++) { if (t[e] == '(') n++; else if (t[e] == ')' && --n == 0) break; }
            if (e >= t.Length || !Reads(t.Substring(i + 2, e - i - 2))) return false; i = e;
        }
        return true;
    }
    // True only when every single part is known to just read. Anything unknown counts as a change.
    public static bool Reads(string c)
    {
        if (c.IndexOfAny(new[] { '`', '&', '>' }) >= 0 || Regex.IsMatch(c, "@['\"]|[\u2018-\u201F]|#")) return false;
        string s = Regex.Replace(c, "'[^']*'|\"[^\"]*\"", delegate(Match m) { return m.Value[0] == '"' && !Inside(m.Value) ? "\u0001" : "''"; });
        s = Regex.Replace(s, @"\[(system\.)?math\]::(min|max|round|floor|ceiling|abs)\s*\(", "(", I); // plain arithmetic
        if (s.IndexOf('\u0001') >= 0 || s.IndexOf('"') >= 0 || Regex.IsMatch(s, @"::|\+\+|--|\$env:\w+\s*[-+*/]?=|\.\s*[\w$']+\s*[-+*/]?=(?!=)|\]\s*[-+*/]?=|-(member\w*|argumentlist|outvariable|ov|pipelinevariable|pv)\b", I)) return false;
        foreach (Match m in Regex.Matches(s, @"\.\s*([\w$']+)\s*\(")) if (!Regex.IsMatch(m.Groups[1].Value, "^(trim|trimend|trimstart|substring|tostring|split|replace|contains|startswith|endswith|tolower|toupper|indexof|padleft|padright|add(seconds|minutes|hours|days))$", I)) return false;
        foreach (Match m in Regex.Matches(s, @"(?<=^|[;|{(=\n\r])[ \t]*([^\s;|{}()=]+)"))
        {
            string w = m.Groups[1].Value; if (w[0] == '$' || w[0] == '\'' || w[0] == '[' || w[0] == '@' || char.IsDigit(w[0])) continue;
            if (Regex.IsMatch(w, "^(foreach-object|%)$", I)) { if (!Regex.IsMatch(s.Substring(m.Index + m.Length), @"^\s*\{")) return false; continue; }
            if (!looks.IsMatch(w) && !(s.LastIndexOf("@{", m.Index + m.Length) >= 0 && Regex.IsMatch(w, "^(n|name|e|expression|l|label)$", I))) return false;
        }
        foreach (Match m in Regex.Matches(s, @"(?<![\w$.])[a-z]+-[a-z]+\b", I)) if (!looks.IsMatch(m.Value) && !m.Value.Equals("foreach-object", StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
    static readonly Regex remove = new Regex(@"\b(remove-item|rm|del|erase|rd|rmdir|ri|clear-content|clear-recyclebin|unlink|rmtree|rimraf|git\s+clean|git\s+reset\s+--hard)\b|robocopy.*/(mir|purge)|::Delete|os\.remove|\.delete\(", I);
    static readonly Regex move = new Regex(@"\b(move-item|move|mv|mi|rename-item|ren|rni)\b|::Move", I);
    static readonly Regex software = new Regex(@"\b(winget|choco|scoop|msiexec|\w+-appxpackage|(un)?install-(module|package|script)|wsl\s+--install)\b|\b(pip3?|npm|pnpm|yarn|gem|cargo|dotnet\s+tool|code)\b.*\b(i|install|add|uninstall|remove|update|upgrade)\b|--install-extension", I);
    static readonly Regex power = new Regex(@"\b(shutdown|restart-computer|stop-computer|logoff|psshutdown)\b", I);
    static readonly Regex send = new Regex(@"\bgit\b.*\bpush\b|\bgh\s+(pr|issue|release|repo|gist|api)\b|\b(npm|yarn|pnpm|cargo)\s+publish\b|send-mailmessage|\b(curl|wget|iwr|irm|invoke-webrequest|invoke-restmethod)\b.*(\s-(d|F|T|X)\b|--(data|form|upload|request)|-method|-body|-infile)|\b(scp|sftp|ftp|ssh)\b|net\.mail|smtplib", I);
    // A command counts as everything it contains, so "install" can't slip through as a plain command.
    public static string Command(string c, bool admin, bool secret)
    {
        string k = "commands"; if (always.IsMatch(c) || own.IsMatch(c) && !Reads(c)) k += "|always"; if (admin || Regex.IsMatch(c, @"-verb\s+runas|\bsudo\b|\brunas\b", I)) k += "|admin"; if (remove.IsMatch(c)) k += "|delete"; if (move.IsMatch(c)) k += "|files"; if (software.IsMatch(c)) k += "|software"; if (power.IsMatch(c)) k += "|power"; if (send.IsMatch(c)) k += "|send"; if (secret) k += "|private"; return k;
    }
    // Says what the command itself does, so a spoken yes never rests only on the AI's own description.
    public static string Title(string kinds)
    {
        List<string> w = new List<string>(); foreach (string k in kinds.Split('|')) { string t = k == "delete" ? "deletes files" : k == "files" ? "moves files" : k == "software" ? "changes installed software" : k == "power" ? "shuts down or restarts" : k == "send" ? "sends data out" : k == "private" ? "touches private data" : k == "admin" ? "uses admin rights" : k == "always" ? "can change the system" : ""; if (t != "" && !w.Contains(t)) w.Add(t); }
        return w.Count == 0 ? "Run this command?" : "Run a command that " + (w.Count == 1 ? w[0] : string.Join(", ", w.GetRange(0, w.Count - 1).ToArray()) + " and " + w[w.Count - 1]) + "?";
    }
    // The agent's own files and places that start programs by themselves.
    public static bool Guarded(string p)
    {
#if TEST
        if (p.IndexOf("\\outside", StringComparison.OrdinalIgnoreCase) > 0) return false;
#endif
        if ((p.TrimEnd('\\') + "\\").StartsWith(Path.GetFullPath(Cfg.Projects).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return false;
        string mine = Path.GetDirectoryName(Path.GetFullPath(Cfg.Data)); foreach (string d in new[] { Cfg.Data, AppDomain.CurrentDomain.BaseDirectory,
#if !TEST
            mine,
#endif
            Environment.GetFolderPath(Environment.SpecialFolder.Startup), Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), Environment.GetFolderPath(Environment.SpecialFolder.Windows) })
        { string f = Path.GetFullPath(d).TrimEnd('\\'); if (string.Equals(p, f, StringComparison.OrdinalIgnoreCase) || p.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase) || f.StartsWith(p.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) return true; }
        return Regex.IsMatch(p, @"\\(WindowsPowerShell|PowerShell)\\.*profile\.ps1$|\\\.(claude|bashrc|profile|gitconfig)", I);
    }
}

// The only way to a protected action. Once something is declined, every further action in that task is refused.
static class Gate
{
    public static volatile bool Declined;
    public static Approval Pending;
    public static void NewTask() { Declined = false; }
    public static void Check() { Stop.Check(); if (Declined) throw new DeclinedException(); }
    // Returns true when you were asked, false when your settings let it through.
    public static bool Ask(string kinds, string title, string body, string detail, string yes, string no)
    {
        Check(); string mode = Allow.Mode(kinds);
        if (mode != "ask") { Log.Add(mode == "auto" ? "automatic" : "notified", title + " | " + detail); if (mode == "notify") Ui.Notice("Without asking: " + title.TrimEnd('?'), detail); return false; }
        // The gravest actions need a real click: a "yes" from a video or another person must not be enough.
        Approval a = new Approval { Title = title, Body = body, Detail = detail, Yes = yes, No = no, ByVoice = Cfg.On("voice_ok", true) && Array.IndexOf(kinds.Split('|'), "always") < 0 };
        Log.Add("ask", title + " | " + detail);
        Pending = a;
        Ui.Ask(a); if (a.ByVoice) Answers.Listen(a); else if (Cfg.On("voice_ok", true)) Speaker.Say(title + " Please click to answer this one.");
        int got = WaitHandle.WaitAny(new WaitHandle[] { a.Done, Stop.Token.WaitHandle });
        Pending = null; Answers.End();
        Ui.Asked();
        if (got == 1 || Stop.Token.IsCancellationRequested) { Log.Add("declined", title + " (stopped)"); throw new StoppedException(); }
        Log.Add(a.Allowed ? "allowed" : "declined", title + (a.Said == null ? "" : " (you said \"" + a.Said + "\")"));
        if (!a.Allowed) { Declined = true; throw new DeclinedException(); }
        return true;
    }
}

// Asks out loud and understands a spoken yes or no. Anything unclear is never taken as a yes.
static class Answers
{
    static readonly string[] yes = { "yes", "yeah", "yep", "yup", "ya", "yea", "sure", "ok", "okay", "alright", "all right", "fine", "go", "go ahead", "go for it", "do it", "do that", "please do", "of course", "absolutely", "definitely", "certainly", "allow", "allow it", "allowed", "approve", "approved", "confirm", "confirmed", "correct", "sounds good", "that's fine", "thats fine", "ja", "jo", "jap", "klar", "na klar", "sicher", "natürlich", "gerne", "mach", "mach das", "mach es", "mach mal", "erlauben", "passt", "in ordnung", "genau", "oui", "ouais", "d'accord", "bien sûr", "vas-y", "sí", "si", "claro", "vale", "dale", "adelante", "certo", "va bene", "sim", "pode", "tak", "jasne", "dobrze" };
    static readonly string[] fill = { "please", "thanks", "thank", "you", "it", "that", "this", "i", "do", "um", "uh", "oh", "well", "bitte", "danke", "doch", "just", "run", "install", "for", "me", "now", "and", "can", "may" };
    static readonly Regex no = new Regex(@"\b(no|nope|nah|not|never|don'?t|do not|stop|cancel|abort|wait|decline|deny|refuse|nein|nee|nö|nicht|kein\w*|abbrechen|halt|warte|non|pas|annule|nunca|cancela|não|nie|niet|unsure|later|maybe|but|if|why|what|which|how)\b", RegexOptions.IgnoreCase);
    // 1 yes, -1 no, 0 unclear
    public static int Read(string s)
    {
        s = Regex.Replace(s.ToLowerInvariant().Replace('\u2019', '\''), @"[^\p{L}\p{N}' -]+", " "); s = Regex.Replace(s, " +", " ").Trim(); if (s == "") return 0; if (no.IsMatch(s)) return -1;
        string left = " " + s + " "; bool any = false; foreach (string y in System.Linq.Enumerable.OrderByDescending(yes, delegate(string x) { return x.Length; })) while (left.Contains(" " + y + " ")) { any = true; left = left.Replace(" " + y + " ", "  "); }
        if (!any || s.Split(' ').Length > 8) return 0; foreach (string w in left.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) if (Array.IndexOf(fill, w) < 0) return 0; return 1;
    }
    public static void End() { Speaker.Silence(); Mic.Cancel(); Ui.Listening(false); }
    public static void Listen(Approval a)
    {
        if (Interlocked.Exchange(ref a.Hearing, 1) == 1) return;
        new Thread((ThreadStart)delegate { try { Run(a); } catch (Exception e) { Log.Add("voice", e.Message); } finally { a.Hearing = 0; if (Gate.Pending == a) Ui.Listening(false); } }) { IsBackground = true }.Start();
    }
    static bool Over(Approval a) { return a.Done.WaitOne(0) || Gate.Pending != a || Stop.Token.IsCancellationRequested; }
    public static void Quiet(Func<bool> over) { while (Speaker.Busy && !over()) Thread.Sleep(40); if (!over()) Thread.Sleep(250); } // never hears its own voice
    static void Run(Approval a)
    {
        if (!a.Spoken) { a.Spoken = true; string b = Regex.Match(a.Body, @"^.*?[.](?=\s|$)").Value; Speaker.Say(a.Title + (b.Length > 0 && b.Length < 160 && b.IndexOf('\\') < 0 ? " " + b : "")); }
        Task.Run((Action)delegate { Ears.Begin(); });
        for (int quiet = 0, unclear = 0; quiet < 3 && unclear < 3; )
        {
            Quiet(delegate { return Over(a); }); if (Over(a)) return;
            Ui.Listening(true); byte[] pcm = Mic.Record(); Ui.Listening(false); if (Over(a)) return; if (pcm == null) { quiet++; continue; }
            Ui.Hearing(true); string t; try { t = Studio.Transcribe(pcm); } finally { if (!Over(a)) Ui.Hearing(false); } if (Over(a)) return; int r = Read(t); Log.Add("heard", "Answer: " + t);
            if (r != 0) { a.Said = t; a.Answer(r > 0); return; }
            if (++unclear < 3) Speaker.Say("Was that a yes or a no?");
        }
    }
}
// A question the agent asks you. Answer out loud, by typing, or with a button.
class Question { public string Text, Got; public string[] Options; public bool Free, Typing; public int Hearing; public readonly ManualResetEvent Done = new ManualResetEvent(false); public void Answer(string s) { lock (this) { if (Done.WaitOne(0)) return; Got = s; Done.Set(); } } }
static class Questions
{
    public static volatile Question Now;
    // Free: any answer counts. Otherwise only one of the options, or null for none of them.
    public static string Ask(string text, string[] options, bool free)
    {
        Stop.Check(); Question q = new Question { Text = text, Options = options, Free = free }; Now = q; Log.Add("question", text + (options.Length > 0 ? " | " + string.Join(", ", options) : ""));
        Ui.Question(q);
        if (Cfg.On("followup", true)) { string o = string.Join(" or ", Array.ConvertAll(options, delegate(string x) { return x.Length > 40 ? x.Substring(0, 40) : x; })); Speaker.Say(text + (o == "" ? "" : " " + o + "?")); Listen(q); }
        int r = WaitHandle.WaitAny(new WaitHandle[] { q.Done, Stop.Token.WaitHandle });
        Now = null; Answers.End(); Ui.Question(null); if (r == 1 || Stop.Token.IsCancellationRequested) throw new StoppedException();
        Log.Add("answer", q.Got ?? "none of them"); if (q.Got == null || !q.Free) return q.Got; string pics = Pics.Note(Pics.Take()); return q.Got + (pics == "" ? "" : pics + " Use look_at_image to see them.");
    }
    static bool Over(Question q) { return q.Typing || q.Done.WaitOne(0) || Now != q || Stop.Token.IsCancellationRequested; }
    public static void Listen(Question q)
    {
        if (Interlocked.Exchange(ref q.Hearing, 1) == 1) return;
        new Thread((ThreadStart)delegate { try { Run(q); } catch (Exception e) { Log.Add("voice", e.Message); } finally { q.Hearing = 0; if (Now == q) Ui.Listening(false); } }) { IsBackground = true }.Start();
    }
    static void Run(Question q)
    {
        Func<bool> over = delegate { return Over(q); }; Task.Run((Action)delegate { Ears.Begin(); });
        for (int quiet = 0, unclear = 0; quiet < 3 && unclear < 3; )
        {
            Answers.Quiet(over); if (Over(q)) return;
            Ui.Listening(true); byte[] pcm = Mic.Record(); Ui.Listening(false); if (Over(q)) return; if (pcm == null) { quiet++; continue; }
            Ui.Hearing(true); string t; try { t = Studio.Transcribe(pcm).Trim(); } finally { if (!Over(q)) Ui.Hearing(false); } if (Over(q)) return; Log.Add("heard", "Answer: " + t);
            if (Take(q, t)) return; if (++unclear < 3) Speaker.Say("Sorry, which one?");
        }
    }
    // Spoken and typed answers go the same way. False when it fits none of the choices.
    public static bool Take(Question q, string t)
    {
        if (t.Trim(' ', '.', '?', '!') == "") return false; bool none; string o = Match(t, q.Options, out none);
        if (o != null) q.Answer(o); else if (none && !q.Free) q.Answer(null); else if (q.Free) q.Answer(t); else return false; return true;
    }
    static readonly string[][] place = { new[] { "first", "one", "1", "1st", "erste", "ersten", "erster", "erstes", "eins" }, new[] { "second", "two", "2", "2nd", "zweite", "zweiten", "zweiter", "zweites", "zwei" }, new[] { "third", "three", "3", "3rd", "dritte", "dritten", "dritter", "drittes", "drei" }, new[] { "fourth", "four", "4", "4th", "vierte", "vierten", "vierter", "viertes", "vier" }, new[] { "fifth", "five", "5", "5th", "fünfte", "fünften", "fünf" } };
    static readonly string[] small = { "the", "one", "option", "number", "please", "bitte", "das", "die", "der", "den", "nummer", "take", "nimm", "i", "want", "uh", "um", "thanks" };
    public static string Match(string said, string[] options, out bool none)
    {
        none = false; if (options.Length == 0) return null; string s = Regex.Replace(said.ToLowerInvariant().Replace('\u2019', '\''), @"[^\p{L}\p{N}' ]+", " "), n = Fuzzy.Norm(s); string[] w = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (n == "") return null;
        foreach (string o in options) if (Fuzzy.Norm(o) == n) return o;
        if (Regex.IsMatch(s, @"\b(none|neither|nothing|never ?mind|cancel|stop|forget it|keine\w*|nichts|egal|abbrechen|vergiss)\b") || w.Length < 4 && Regex.IsMatch(s, @"^\s*(no|nope|nein)\b")) { none = true; return null; }
        if (Regex.IsMatch(s, @"\b(not|don't|except|nicht|außer)\b")) return null;
        // The option named in the answer, if it is only one of them.
        string hit = null; int hits = 0; foreach (string o in options) { string m = Fuzzy.Norm(o); if (m.Length > 2 && n.Contains(m) || m.Length > 1 && Array.Exists(w, delegate(string x) { return x == m; })) { hit = o; hits++; } } if (hits == 1) return hit; if (hits > 1) return null;
        // "the second one"
        if (w.Length <= 5)
        {
            List<string> left = new List<string>(w); if (left.Count > 1) left.RemoveAll(delegate(string x) { return Array.IndexOf(small, x) >= 0; }); if (left.Count == 0 && Array.IndexOf(w, "one") >= 0) left.Add("one");
            if (left.Count == 1) { if (left[0] == "last" || left[0] == "letzte" || left[0] == "letzten") return options[options.Length - 1]; for (int i = 0; i < place.Length && i < options.Length; i++) if (Array.IndexOf(place[i], left[0]) >= 0) return options[i]; }
            // A word that belongs to only one option, such as "studio" for Roblox Studio, or a slightly misheard name.
            foreach (string o in options) { string low = o.ToLowerInvariant(); if (left.Count > 0 && left.TrueForAll(delegate(string x) { return x.Length > 2 && Array.IndexOf(low.Split(' ', '-', '_', '.', ','), x) >= 0; }) || Fuzzy.Norm(o).Length > 4 && Fuzzy.Distance(n, Fuzzy.Norm(o)) <= Fuzzy.Norm(o).Length / 5) { hit = o; hits++; } } if (hits == 1) return hit;
        }
        return null;
    }
}
class DeclinedException : Exception { public DeclinedException() : base("The user declined. This task is over: do not try another way, just say in one short sentence that you stopped.") { } }

static class Undo
{
    static readonly object gate = new object();
    static string F { get { return Path.Combine(Cfg.Data, "undo.json"); } }
    static List<Map> Read()
    {
        List<Map> l = new List<Map>();
        try { foreach (object o in Json.Parse(File.ReadAllText(F)).A("items")) l.Add(Json.AsMap(o)); } catch { }
        return l;
    }
    static void Save(List<Map> l) { while (l.Count > 100) l.RemoveAt(0); Map m = new Map(); m["items"] = l.ToArray(); File.WriteAllText(F, Json.Write(m)); }
    public static void Add(string type, string path, string other)
    {
        Map m = new Map(); m["type"] = type; m["path"] = path; m["other"] = other ?? "";
        if (type == "write" || type == "create") m["hash"] = Files.Hash(path);
        lock (gate) { List<Map> l = Read(); l.Add(m); Save(l); }
    }
    public static string Backup(string path)
    {
        string dir = Path.Combine(Cfg.Data, "backups"); Directory.CreateDirectory(dir);
        string b = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd-HHmmss-") + Guid.NewGuid().ToString("N").Substring(0, 6) + Path.GetExtension(path));
        File.Copy(path, b); return b;
    }
    public static string Describe()
    {
        List<Map> l; lock (gate) l = Read();
        if (l.Count == 0) return null;
        Map m = l[l.Count - 1];
        switch (m.S("type"))
        {
            case "write": return "Put back the earlier version of " + m.S("path");
            case "create": return "Move the new file " + m.S("path") + " to the Recycle Bin";
            case "move": return "Move " + m.S("other") + " back to " + m.S("path");
            default: return "Restore " + m.S("path") + " from the Recycle Bin";
        }
    }
    public static string Run()
    {
        lock (gate)
        {
            List<Map> l = Read(); if (l.Count == 0) return "There is nothing to undo.";
            Map m = l[l.Count - 1]; string p = m.S("path"), o = m.S("other"), t = m.S("type");
            if ((t == "write" || t == "create") && File.Exists(p) && Files.Hash(p) != m.S("hash")) throw new Exception(p + " was changed since, so I left it alone.");
            if (t == "write") File.Copy(o, p, true);
            else if (t == "create") { if (File.Exists(p)) Files.Recycle(p); }
            else if (t == "move")
            {
                if (File.Exists(p) || Directory.Exists(p)) throw new Exception("Something else is already at " + p + ".");
                if (Directory.Exists(o)) Directory.Move(o, p); else File.Move(o, p);
            }
            else Files.Restore(p);
            l.RemoveAt(l.Count - 1); Save(l);
            string d = "Undone: " + t + " " + p; Log.Add("undo", d); return d;
        }
    }
}

static class Files
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct OP { public IntPtr h; public uint f; public string from, to; public ushort flags; public bool aborted; public IntPtr map; public string title; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref OP o);
    public static string Hash(string p)
    {
        try { using (SHA256 s = SHA256.Create()) using (FileStream f = File.OpenRead(p)) return BitConverter.ToString(s.ComputeHash(f)).Replace("-", ""); } catch { return ""; }
    }
    public static void Recycle(string p)
    {
        OP o = new OP(); o.f = 3; o.from = p + "\0\0"; o.flags = 0x40 | 0x4 | 0x400 | 0x4000; // undo-able, quiet; 0x4000 fails rather than deleting for good
        int r = SHFileOperation(ref o);
        if (r != 0 || o.aborted || File.Exists(p) || Directory.Exists(p)) throw new Exception("Windows couldn't move it to the Recycle Bin (code " + r + "). Nothing was deleted for good.");
    }
    public static void Restore(string p)
    {
        dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
        dynamic best = null; DateTime when = DateTime.MinValue;
        foreach (dynamic i in sh.NameSpace(10).Items())
        {
            string from = Convert.ToString(i.ExtendedProperty("System.Recycle.DeletedFrom"));
            string real = Path.GetFileName(p);
            string name = Convert.ToString(i.Name);
            if (!string.Equals(from, Path.GetDirectoryName(p), StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.Equals(name, real, StringComparison.OrdinalIgnoreCase) && !string.Equals(name, Path.GetFileNameWithoutExtension(real), StringComparison.OrdinalIgnoreCase)) continue;
            DateTime d; try { d = (DateTime)i.ExtendedProperty("System.Recycle.DateDeleted"); } catch { d = DateTime.MinValue.AddDays(1); }
            if (d > when) { when = d; best = i; }
        }
        if (best == null) throw new Exception("It is no longer in the Recycle Bin.");
        if (File.Exists(p) || Directory.Exists(p)) throw new Exception("Something else is already at " + p + ".");
        string src = best.Path;
        if (Directory.Exists(src)) Directory.Move(src, p); else File.Move(src, p);
    }
    // True only for a real path inside the projects folder: no links that lead elsewhere, no alternate streams.
    public static bool InProjects(string full)
    {
        string root = Path.GetFullPath(Cfg.Projects).TrimEnd('\\') + "\\";
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || full.IndexOf(':', 2) >= 0) return false;
        for (string d = full; d != null && d.Length >= root.Length - 1; d = Path.GetDirectoryName(d))
        {
            try { if ((File.Exists(d) || Directory.Exists(d)) && IsLink(d)) return false; } catch { return false; }
        }
        return true;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct FIND { public uint attr; public long a, b, c; public uint hi, lo, tag, r1; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string n; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string alt; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindFirstFile(string p, out FIND d);
    [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);
    static bool IsLink(string p)
    {
        FIND d; IntPtr h = FindFirstFile(p, out d); if (h == new IntPtr(-1)) return true; FindClose(h);
        return (d.attr & 0x400) != 0 && (d.tag == 0xA0000003 || d.tag == 0xA000000C); // junction or symbolic link; OneDrive tags are fine
    }
}
