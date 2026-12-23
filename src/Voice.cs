using System.Text.RegularExpressions;
// Microphone, speaker and VoiceStudio (speech in and out). Windows' own voice is the backup.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

static class Wave
{
    [StructLayout(LayoutKind.Sequential, Pack = 2)] public struct FMT { public ushort tag, ch; public uint rate, bps; public ushort align, bits, extra; }
    [StructLayout(LayoutKind.Sequential)] public struct HDR { public IntPtr data; public uint len, rec; public IntPtr user; public uint flags, loops; public IntPtr next, res; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct CAPS { public ushort mid, pid; public uint ver; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name; public uint formats; public ushort ch, res; }
    [DllImport("winmm.dll")] public static extern int waveInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] public static extern int waveInGetDevCaps(IntPtr id, out CAPS c, int size);
    [StructLayout(LayoutKind.Sequential)] public struct TIME { public uint type, value, pad; }
    [DllImport("winmm.dll")] public static extern int waveInOpen(out IntPtr h, int dev, ref FMT f, IntPtr cb, IntPtr inst, int flags);
    [DllImport("winmm.dll")] public static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] public static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] public static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] public static extern int waveInStart(IntPtr h);
    [DllImport("winmm.dll")] public static extern int waveInReset(IntPtr h);
    [DllImport("winmm.dll")] public static extern int waveInClose(IntPtr h);
    [DllImport("winmm.dll")] public static extern int waveOutOpen(out IntPtr h, int dev, ref FMT f, IntPtr cb, IntPtr inst, int flags);
    [DllImport("winmm.dll")] public static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] public static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] public static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
    [DllImport("winmm.dll")] public static extern int waveOutReset(IntPtr h);
    [DllImport("winmm.dll")] public static extern int waveOutClose(IntPtr h);
    [DllImport("winmm.dll")] public static extern int waveOutGetPosition(IntPtr h, ref TIME t, int size);
    public static readonly int HS = Marshal.SizeOf(typeof(HDR));
    public static FMT Pcm(uint rate) { return new FMT { tag = 1, ch = 1, rate = rate, bps = rate * 2, align = 2, bits = 16 }; }
    public static byte[] File(byte[] pcm, int rate)
    {
        MemoryStream m = new MemoryStream(); BinaryWriter w = new BinaryWriter(m);
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + pcm.Length); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(pcm.Length); w.Write(pcm); w.Flush(); return m.ToArray();
    }
}

static class Mic
{
    static volatile bool finish, cancel;
    public static volatile bool Active;
    public static volatile float Level;
    public static string[] Names()
    {
        List<string> l = new List<string>(); for (int i = 0; i < Wave.waveInGetNumDevs(); i++) { Wave.CAPS c; l.Add(Wave.waveInGetDevCaps(new IntPtr(i), out c, Marshal.SizeOf(typeof(Wave.CAPS))) == 0 ? c.name : ""); } return l.ToArray();
    }
    public static void Finish() { finish = true; }
    public static void Cancel() { cancel = true; }
    // Hands over 50 ms pieces with their loudness until the callback says false.
#if TEST
    public static byte[] Live; public static void Stream(Func<byte[], double, bool> on)
    {
        while (true) { Thread.Sleep(50); byte[] b = new byte[1600], l = Live; if (l != null) { int n = Math.Min(1600, l.Length); Buffer.BlockCopy(l, 0, b, 0, n); if (l.Length <= 1600) Live = null; else { byte[] r = new byte[l.Length - 1600]; Buffer.BlockCopy(l, 1600, r, 0, r.Length); Live = r; } } if (!on(b, Rms(b))) return; }
    }
#else
    public static void Stream(Func<byte[], double, bool> on)
    {
        IntPtr h; Wave.FMT f = Wave.Pcm(16000); string want = Cfg.Get("mic", ""); int e = Wave.waveInOpen(out h, want == "" ? -1 : Array.IndexOf(Names(), want), ref f, IntPtr.Zero, IntPtr.Zero, 0); if (e != 0) throw new Exception("the microphone can't be opened (" + e + ")");
        const int N = 12, LEN = 1600; IntPtr[] hd = new IntPtr[N], dt = new IntPtr[N];
        try
        {
            for (int i = 0; i < N; i++) { dt[i] = Marshal.AllocHGlobal(LEN); hd[i] = Marshal.AllocHGlobal(Wave.HS); Marshal.StructureToPtr(new Wave.HDR { data = dt[i], len = LEN }, hd[i], false); Wave.waveInPrepareHeader(h, hd[i], Wave.HS); Wave.waveInAddBuffer(h, hd[i], Wave.HS); }
            Wave.waveInStart(h); int at = 0; DateTime heard = DateTime.UtcNow;
            while (true)
            {
                Wave.HDR q = (Wave.HDR)Marshal.PtrToStructure(hd[at], typeof(Wave.HDR)); if ((q.flags & 1) == 0) { if ((DateTime.UtcNow - heard).TotalSeconds > 3) return; Thread.Sleep(8); continue; }
                heard = DateTime.UtcNow; byte[] b = new byte[LEN]; Marshal.Copy(dt[at], b, 0, LEN); Wave.waveInAddBuffer(h, hd[at], Wave.HS); at = (at + 1) % N; if (!on(b, Rms(b))) return;
            }
        }
        finally { Wave.waveInReset(h); for (int i = 0; i < N; i++) if (hd[i] != IntPtr.Zero) { Wave.waveInUnprepareHeader(h, hd[i], Wave.HS); Marshal.FreeHGlobal(hd[i]); Marshal.FreeHGlobal(dt[i]); } Wave.waveInClose(h); }
    }
#endif
    static double Rms(byte[] b) { double s = 0; for (int i = 0; i + 1 < b.Length; i += 2) { short v = BitConverter.ToInt16(b, i); s += v * (double)v; } return Math.Sqrt(s / (b.Length / 2)); }
    // Records until you pause, press the hotkey again, or 30 s pass. Null = nothing was said or it was cancelled.
    public static byte[] Record()
    {
        finish = cancel = false; Active = true;
#if TEST
        { byte[] f = Fake; Fake = null; for (int i = 0; i < 15 && !cancel; i++) Thread.Sleep(100); Active = false; return cancel ? null : f; } // tests never open the microphone
    }
    public static byte[] Fake;
    static byte[] Real()
    {
#endif
        IntPtr h; Wave.FMT f = Wave.Pcm(16000);
        string want = Cfg.Get("mic", ""); int dev = want == "" ? -1 : Array.IndexOf(Names(), want); // -1 is the Windows default, also when the chosen one is unplugged
        int pause = (int)(Cfg.Num("pause", 1.1, .5, 4) * 20);
        int e = Wave.waveInOpen(out h, dev, ref f, IntPtr.Zero, IntPtr.Zero, 0);
        if (e != 0) { Active = false; throw new Exception("I can't use the microphone (Windows error " + e + "). Check Settings, Privacy, Microphone."); }
        const int N = 6, LEN = 1600; // 50 ms each
        IntPtr[] hd = new IntPtr[N], dt = new IntPtr[N];
        MemoryStream all = new MemoryStream();
        try
        {
            for (int i = 0; i < N; i++)
            {
                dt[i] = Marshal.AllocHGlobal(LEN); hd[i] = Marshal.AllocHGlobal(Wave.HS);
                Marshal.StructureToPtr(new Wave.HDR { data = dt[i], len = LEN }, hd[i], false);
                Wave.waveInPrepareHeader(h, hd[i], Wave.HS); Wave.waveInAddBuffer(h, hd[i], Wave.HS);
            }
            Wave.waveInStart(h);
            byte[] b = new byte[LEN]; int at = 0, quiet = 0, loud = 0, ticks = 0; double floor = 0;
            DateTime end = DateTime.UtcNow.AddSeconds(32);
            while (!cancel && !finish && !Stop.Token.IsCancellationRequested && DateTime.UtcNow < end)
            {
                Wave.HDR q = (Wave.HDR)Marshal.PtrToStructure(hd[at], typeof(Wave.HDR));
                if ((q.flags & 1) == 0) { Thread.Sleep(8); continue; }
                Marshal.Copy(dt[at], b, 0, LEN); all.Write(b, 0, (int)q.rec);
                Wave.waveInAddBuffer(h, hd[at], Wave.HS); at = (at + 1) % N; ticks++;
                double s = 0; for (int i = 0; i < LEN; i += 2) { short v = BitConverter.ToInt16(b, i); s += v * (double)v; }
                double rms = Math.Sqrt(s / (LEN / 2)); Level = (float)Math.Min(1, rms / 3500);
                if (ticks <= 4) { floor = Math.Max(floor, Math.Min(rms, 400)); continue; }
                if (rms < floor) floor = floor * .9 + rms * .1;
                if (rms > Math.Max(260, floor * 2.6)) { loud++; quiet = 0; } else quiet++;
                if (loud >= 4 && quiet >= pause) break;
                if (loud < 4 && ticks > 140) break;
            }
            return cancel || Stop.Token.IsCancellationRequested || (loud < 4 && !finish) || all.Length < 6400 ? null : all.ToArray();
        }
        finally
        {
            Wave.waveInReset(h);
            for (int i = 0; i < N; i++) if (hd[i] != IntPtr.Zero) { Wave.waveInUnprepareHeader(h, hd[i], Wave.HS); Marshal.FreeHGlobal(hd[i]); Marshal.FreeHGlobal(dt[i]); }
            Wave.waveInClose(h); Active = false; Level = 0;
        }
    }
}

static class Studio
{
#if TEST
    static readonly string Url = "http://127.0.0.1:" + (Environment.GetEnvironmentVariable("NT_VOICE_PORT") ?? "3900");
#else
    const string Url = "http://127.0.0.1:3900";
#endif
    static Job job; static int starting;
    public static volatile bool Ready, VoiceWarm;
    static HttpWebRequest Req(string path, int ms)
    {
        HttpWebRequest r = (HttpWebRequest)WebRequest.Create(Url + path);
        r.Proxy = null; r.Timeout = ms; r.ReadWriteTimeout = ms; r.ServicePoint.Expect100Continue = false; r.ServicePoint.ConnectionLimit = 8; return r;
    }
    static string Text(HttpWebRequest r) { using (WebResponse w = r.GetResponse()) using (StreamReader s = new StreamReader(w.GetResponseStream(), Encoding.UTF8)) return s.ReadToEnd(); }
    static bool Ok() { try { return Json.Parse(Text(Req("/health", 1500))).S("status") == "ok"; } catch { return false; } }
    public static void Begin() { Task.Run((Action)delegate { try { Start(); } catch (Exception e) { failed = DateTime.UtcNow; Log.Add("voice", "VoiceStudio didn't start: " + e.Message); } }); }
    // Uses VoiceStudio if it is already open; otherwise starts only its local server, without a window.
    static void Start()
    {
        if (Interlocked.Exchange(ref starting, 1) == 1) return;
        try
        {
            Ready = Ok();
            if (!Ready)
            {
                bool there = true; try { Text(Req("/health", 1500)); } catch (WebException e) { there = e.Response != null; }
                if (!there && AppOpen) for (int n = 0; n < 20 && !there; n++) { Thread.Sleep(1000); there = Ok(); } // the app may be starting its own
                if (!there)
                {
                    string rt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"VoiceStudio\runtime\project");
                    string py = Path.Combine(rt, @".venv\Scripts\python.exe");
                    if (!File.Exists(py)) throw new Exception("it isn't installed or was never opened");
                    ProcessStartInfo i = new ProcessStartInfo(py, "main.py") { WorkingDirectory = Path.Combine(rt, "backend"), UseShellExecute = false, CreateNoWindow = true };
                    i.EnvironmentVariables["OMNIVOICE_CACHE_DIR"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OmniVoice\hf_cache");
                    i.EnvironmentVariables["OMNIVOICE_PORT"] = "3900"; i.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
                    if (job != null) job.Kill();
                    job = new Job(false, false); job.Add(Process.Start(i));
                }
                for (int n = 0; n < 90 && !Ready; n++) { Thread.Sleep(1000); Ready = Ok(); }
                if (!Ready) throw new Exception("no answer after 90 seconds");
            }
            Task a = Task.Run((Action)delegate { Speak("Ready.", delegate { return true; }); });
            if (!Ears.Begin()) try { Hear(new byte[32000], 90000); } catch { }
            a.Wait(); Info.Write();
        }
        finally { starting = 0; }
    }
    static bool AppOpen { get { return Process.GetProcessesByName("VoiceStudio").Length > 0; } }
    // An open VoiceStudio window uses the same server, so it is only ended when nobody else needs it.
    public static void Quit() { if (job != null && !AppOpen) job.Kill(); }
    static readonly SemaphoreSlim line = new SemaphoreSlim(1, 1);
    // One sentence at a time, because VoiceStudio refuses work that piles up. Waits while the voice is loading or busy.
    // Null means VoiceStudio really can't do it, not just that it is slow.
    public static byte[] Speak(string text, Func<bool> wanted)
    {
        DateTime end = DateTime.UtcNow.AddSeconds(75); line.Wait();
        try
        {
            while (wanted() && DateTime.UtcNow < end)
            {
                if (!Ready) { if (starting == 0) { if (failed > DateTime.UtcNow.AddSeconds(-60)) return null; Begin(); } Thread.Sleep(400); continue; }
                try { byte[] b = Fetch(text, 60000); VoiceWarm = true; if (b.Length >= 200) return b; return null; }
                catch (WebException e)
                {
                    HttpWebResponse r = e.Response as HttpWebResponse; int code = r == null ? 0 : (int)r.StatusCode; if (r != null) r.Close();
                    Log.Add("voice", "VoiceStudio: " + (code == 0 ? e.Message : "answer " + code)); if (code == 0 && e.Status != WebExceptionStatus.Timeout) Ready = false; else if (code != 429 && code != 503) return null; Thread.Sleep(700);
                }
            }
            return null;
        }
        finally { line.Release(); }
    }
    static DateTime failed = DateTime.MinValue;
    // Loads the voice again if VoiceStudio put it away after a quiet spell. Called as soon as you start talking.
    public static void Warm() { if (Cfg.On("mute", false) || Cfg.Get("voice", "").StartsWith("win:")) return; Task.Run((Action)delegate { if (line.CurrentCount > 0) Speak("Ready.", delegate { return true; }); }); }
    public static byte[] Fetch(string text, int ms)
    {
        Map m = new Map(); m["input"] = text; m["voice"] = VoiceId; m["speed"] = Cfg.Num("speed", 1, .6, 1.8); m["response_format"] = "pcm";
        HttpWebRequest r = Req("/v1/audio/speech", ms); r.Method = "POST"; r.ContentType = "application/json";
        byte[] b = Encoding.UTF8.GetBytes(Json.Write(m));
        using (Stream s = r.GetRequestStream()) s.Write(b, 0, b.Length);
        using (WebResponse w = r.GetResponse()) using (MemoryStream o = new MemoryStream()) { w.GetResponseStream().CopyTo(o); return o.ToArray(); }
    }
    static string VoiceId { get { string v = Cfg.Get("voice", ""); return v.StartsWith("vs:") ? v.Substring(3) : "Demo Voice"; } }
    // Your saved voices as "id\tname"; null when VoiceStudio isn't running.
    public static List<string[]> Voices()
    {
        if (!Ready) return null;
        try { List<string[]> l = new List<string[]>(); foreach (object o in Json.Parse(Text(Req("/v1/audio/voices", 25000))).A("voices")) { Map v = Json.AsMap(o); if (v.S("type") != "openai_alias" && v.S("voice_id") != "") l.Add(new[] { "vs:" + v.S("voice_id"), v.S("name") }); } return l; } catch { return null; }
    }
    static string Hear(byte[] pcm, int ms)
    {
        string bd = "----nt" + Guid.NewGuid().ToString("N"); MemoryStream o = new MemoryStream();
        Action<string> w = delegate(string s) { byte[] b = Encoding.UTF8.GetBytes(s); o.Write(b, 0, b.Length); };
        w("--" + bd + "\r\nContent-Disposition: form-data; name=\"response_format\"\r\n\r\njson\r\n");
        string lang = Cfg.Get("language", ""); if (lang != "") w("--" + bd + "\r\nContent-Disposition: form-data; name=\"language\"\r\n\r\n" + lang + "\r\n");
        w("--" + bd + "\r\nContent-Disposition: form-data; name=\"file\"; filename=\"speech.wav\"\r\nContent-Type: audio/wav\r\n\r\n");
        byte[] f = Wave.File(pcm, 16000); o.Write(f, 0, f.Length); w("\r\n--" + bd + "--\r\n");
        HttpWebRequest r = Req("/v1/audio/transcriptions", ms); r.Method = "POST"; r.ContentType = "multipart/form-data; boundary=" + bd;
        using (Stream s = r.GetRequestStream()) o.WriteTo(s);
        return Json.Parse(Text(r)).S("text").Trim();
    }
    public static string Transcribe(byte[] pcm)
    {
        string own = Ears.Hear(pcm); if (own != null) return own;
        if (!Ready) { Begin(); Ui.State("thinking", "Starting VoiceStudio"); for (int i = 0; i < 120 && !Ready; i++) Stop.Sleep(500); Ui.State("thinking", "Understanding"); }
        try { return Hear(pcm, 45000); }
        catch (Exception e) { Ready = false; Log.Add("voice", "VoiceStudio couldn't transcribe: " + e.Message); }
        using (System.Speech.Recognition.SpeechRecognitionEngine en = new System.Speech.Recognition.SpeechRecognitionEngine())
        {
            en.LoadGrammar(new System.Speech.Recognition.DictationGrammar());
            en.SetInputToWaveStream(new MemoryStream(Wave.File(pcm, 16000)));
            System.Speech.Recognition.RecognitionResult r = en.Recognize(); return r == null ? "" : r.Text;
        }
    }
}

// Understands speech with the Parakeet model that VoiceStudio downloaded. It runs on the processor in its own small process,
// so it never fights the voice for graphics memory and keeps working when VoiceStudio is busy or closed.
static class Ears
{
    const string Script = @"import sys,struct,json
import numpy as np, sherpa_onnx
m=sys.argv[1]+'/'
r=sherpa_onnx.OfflineRecognizer.from_transducer(encoder=m+'encoder.int8.onnx',decoder=m+'decoder.int8.onnx',joiner=m+'joiner.int8.onnx',tokens=m+'tokens.txt',num_threads=4,model_type='nemo_transducer')
i=sys.stdin.buffer
while True:
    h=i.read(4)
    if len(h)<4: break
    x=np.frombuffer(i.read(struct.unpack('<i',h)[0]),dtype='<i2').astype(np.float32)/32768
    s=r.create_stream(); s.accept_waveform(16000,x); r.decode_stream(s)
    print(json.dumps({'text':s.result.text}),flush=True)
";
    static readonly object gate = new object(); static Process p; static Job job; static DateTime failed = DateTime.MinValue;
    static string Model()
    {
        string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"OmniVoice\hf_cache\models--csukuangfj--sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8\snapshots");
        if (Directory.Exists(d)) foreach (string s in Directory.GetDirectories(d)) if (File.Exists(Path.Combine(s, "encoder.int8.onnx")) && File.Exists(Path.Combine(s, "tokens.txt"))) return s; return null;
    }
    // False when the model isn't on this computer or just failed; VoiceStudio's own listening is used then.
    public static bool Begin()
    {
        lock (gate)
        {
            if (p != null && !p.HasExited) return true; if (failed > DateTime.UtcNow.AddMinutes(-2)) return false;
            string py = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"VoiceStudio\runtime\project\.venv\Scripts\python.exe"), m = Model(); if (m == null || !File.Exists(py)) return false;
            try
            {
                if (job != null) job.Kill(); job = new Job(false);
                p = Process.Start(new ProcessStartInfo(py, "-I -c \"" + Script.Replace("\r", "") + "\" \"" + m + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 });
                job.Add(p); return true;
            }
            catch (Exception e) { failed = DateTime.UtcNow; Log.Add("voice", "Parakeet didn't start: " + e.Message); p = null; return false; }
        }
    }
    // Null means it couldn't be used.
    public static string Hear(byte[] pcm)
    {
        if (!Begin()) return null;
        lock (gate)
        {
            try
            {
                Process mine = p; Stream s = mine.StandardInput.BaseStream; s.Write(BitConverter.GetBytes(pcm.Length), 0, 4); s.Write(pcm, 0, pcm.Length); s.Flush();
                Task<string> t = mine.StandardOutput.ReadLineAsync(); if (!t.Wait(20000) || t.Result == null) throw new Exception("no answer"); return Json.Parse(t.Result).S("text").Trim();
            }
            catch (Exception e) { failed = DateTime.UtcNow; Log.Add("voice", "Parakeet stopped: " + (e.InnerException ?? e).Message); job.Kill(); p = null; return null; }
        }
    }
}

// Lets you talk over the agent. While it speaks, the microphone hears the agent too, so only words that it isn't saying itself count.
static class Cut
{
    public static readonly string[] Stops = { "stop", "stop it", "wait", "wait a second", "wait a minute", "hold on", "hang on", "pause", "quiet", "be quiet", "silence", "shut up", "enough", "that's enough", "cancel", "cancel that", "never mind", "nevermind", "no stop", "okay stop", "ok stop", "stopp", "stop mal", "warte", "warte mal", "halt", "moment", "moment mal", "ruhe", "sei leise", "genug", "hör auf", "abbrechen" };
    static readonly string[] waits = { "wait", "wait a second", "wait a minute", "hold on", "hang on", "pause", "warte", "warte mal", "moment", "moment mal", "hey", "excuse me", "sorry" };
    static readonly string[] cues = { "actually", "no", "hey", "but", "listen", "sorry", "nein", "aber", "eigentlich", "hallo", "hello" };
    static string Mode { get { string m = Cfg.Get("interrupt", "talk"); return m == "words" || m == "off" ? m : "talk"; } }
    static string[] Words(string s) { return Regex.Replace(s.ToLowerInvariant().Replace('\u2019', '\''), @"[^\p{L}\p{N}' ]+", " ").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); }
    static bool Own(string w, string[] mine) { return Array.Exists(mine, delegate(string m) { return m == w || w.Length > 3 && m.Length > 3 && (Fuzzy.Distance(w, m) <= (w.Length > 6 ? 2 : 1) || m.StartsWith(w) || w.StartsWith(m)); }); }
    // How sure it is that you are talking: 3 = many words of your own, 2 = a stop word, 1 = several words of your own, 0 = just the agent or noise.
    public static int Judge(string heard, string own)
    {
        string[] h = Words(heard), mine = Words(own); if (h.Length == 0) return 0; string all = " " + string.Join(" ", h) + " ", said = " " + string.Join(" ", mine) + " ";
        foreach (string s in Stops) if (all.Contains(" " + s + " ") && !said.Contains(" " + s + " ")) return 2;
        h = Words(Clean(heard, own)); int fresh = 0; foreach (string w in h) if (w.Length > 1 && !Own(w, mine)) fresh++; if (h.Length > 0 && Array.IndexOf(cues, h[0]) >= 0 && !Own(h[0], mine)) fresh++; return fresh * 2 < h.Length ? 0 : fresh >= 5 ? 3 : fresh >= 3 ? 1 : 0;
    }
    // Your words without the bit of the agent's own voice at the start.
    public static string Clean(string heard, string own)
    {
        string[] w = heard.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), mine = Words(own); int from = 0, run = 0;
        for (int i = 0; i < w.Length; i++) { string[] x = Words(w[i]); if (x.Length > 0 && Own(x[0], mine)) { run++; if (run >= 3 || run == i + 1) from = i + 1; } else run = 0; if (i - from > 5) break; }
        return from >= w.Length ? "" : string.Join(" ", w, from, w.Length - from).Trim();
    }
    public static bool Only(string s, string[] list) { string n = string.Join(" ", Words(s)); n = Regex.Replace(n, @"^(hey|okay|ok|please|no|oh) (?=.)| (please|now|bitte|jetzt)$", ""); foreach (string x in list) if (n == x || n == x + " " + x) return true; return n == ""; }
    static bool Free { get { return !Mic.Active && Gate.Pending == null && Questions.Now == null && Mode != "off"; } }
    public static void Begin() { new Thread(Loop) { IsBackground = true }.Start(); }
    static void Loop()
    {
        while (true)
        {
            Thread.Sleep(60); if (!Free || !Speaker.Talking && !(Agent.Busy && Agent.BySpeech)) continue;
            try { Watch(); } catch (Exception e) { Log.Add("voice", "Interrupting: " + e.Message); Thread.Sleep(15000); }
        }
    }
    static void Watch()
    {
        if (!Ears.Begin()) { Thread.Sleep(5000); return; }
        List<byte[]> last = new List<byte[]>(); int n = 0, loud = 0; DateTime hint = DateTime.MinValue; DateTime idle = DateTime.UtcNow; string got = null;
        Mic.Stream(delegate(byte[] b, double rms)
        {
            bool talking = Speaker.Talking; if (talking || Agent.Busy && Agent.BySpeech) idle = DateTime.UtcNow; if (!Free || DateTime.UtcNow - idle > TimeSpan.FromSeconds(.7)) return false;
            last.Add(b); if (last.Count > 50) last.RemoveAt(0); if (rms > 260) loud++; if (++n % 11 != 0 || last.Count < 12) return true; bool any = loud >= 3; loud = 0; if (!any) return true;
            string t = Ears.Hear(Join(last)); if (string.IsNullOrEmpty(t)) return true; string own = Speaker.Recent; int j = Judge(t, own);
            bool now = j == 2 && (talking || Words(t).Length <= 5) || talking && Mode == "talk" && (j == 3 || j == 1 && DateTime.UtcNow - hint < TimeSpan.FromSeconds(1.9)); if (j == 1) hint = DateTime.UtcNow; if (!now) return true;
            got = t; return false;
        });
        if (got == null || !Free) return;
        // Quiet at once, then hear you out.
        string mine = Speaker.Recent; Speaker.Hush(); Ui.State("listening", "Go ahead"); Log.Add("interrupted", got);
        List<byte[]> all = new List<byte[]>(last); int quiet = 0, max = 0, pause = (int)(Cfg.Num("pause", 1.1, .5, 4) * 20); double floor = 200;
        Mic.Stream(delegate(byte[] b, double rms) { all.Add(b); if (rms < floor) floor = floor * .9 + rms * .1; if (rms > Math.Max(260, floor * 2.6)) quiet = 0; else quiet++; return quiet < pause && ++max < 600 && Gate.Pending == null && !Mic.Active; });
        string said = Clean(Ears.Hear(Join(all)) ?? "", mine); Agent.Interrupted(said, Only(said, Stops) && !Only(said, waits) ? 2 : Only(said, waits) ? 1 : 0);
    }
    static byte[] Join(List<byte[]> l) { MemoryStream m = new MemoryStream(); foreach (byte[] b in l) m.Write(b, 0, b.Length); return m.ToArray(); }
}

// Speaks sentence by sentence and tells the island how many words have been said.
static class Speaker
{
    class Part { public string Text; public Task<byte[]> Audio; public int Turn; public bool Quiet, Win; }
    static readonly Queue<Part> q = new Queue<Part>();
    static volatile int turn; static int busy;
    public static volatile float Level;
    public static bool Busy { get { lock (q) return busy > 0 || q.Count > 0; } }
    public static event Action Finished;
    static Speaker() { Thread t = new Thread(Loop) { IsBackground = true }; t.Start(); }
    public static void Say(string s)
    {
        s = s.Trim(); if (s == "") return;
        int my = turn; Part p = new Part { Text = s, Turn = my };
        p.Quiet = Cfg.On("mute", false); p.Win = Cfg.Get("voice", "").StartsWith("win:");
        if (!p.Quiet && !p.Win) p.Audio = Task.Factory.StartNew(delegate { return Studio.Speak(s, delegate { return my == turn; }); }, TaskCreationOptions.LongRunning);
        lock (q) { q.Enqueue(p); Monitor.Pulse(q); }
    }
    // What it said out loud in the last seconds, and whether it is making sound right now.
    static readonly List<KeyValuePair<DateTime, string>> said = new List<KeyValuePair<DateTime, string>>();
    public static volatile bool Talking;
    public static string Recent { get { lock (said) { said.RemoveAll(delegate(KeyValuePair<DateTime, string> x) { return x.Key < DateTime.UtcNow.AddSeconds(-40); }); return string.Join(" ", said.ConvertAll(delegate(KeyValuePair<DateTime, string> x) { return x.Value; }).ToArray()); } } }
    // Quiet without ending the turn: what was waiting to be said is dropped, and nobody is told that it finished.
    static volatile int hushed = -1; public static void Hush() { hushed = turn; Silence(); }
    public static void Silence() { lock (q) { turn++; q.Clear(); } }
    static void Loop()
    {
        while (true)
        {
            Part p; lock (q) { while (q.Count == 0) Monitor.Wait(q); p = q.Dequeue(); busy = 1; }
            try { Play(p); } catch (Exception e) { Log.Add("voice", e.Message); }
            bool end; lock (q) { busy = 0; end = q.Count == 0; }
            Level = 0; Action f = Finished; if (end && f != null && p.Turn > hushed) f();
        }
    }
    static void Play(Part p)
    {
        Ui.Speaking(p.Text, 0);
        int words = p.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length;
        byte[] a = null; uint rate = 24000;
        if (p.Quiet)
        {
            for (int i = 1; i <= words && p.Turn == turn; i++) { Ui.Speaking(p.Text, i); Thread.Sleep(90); }
            return;
        }
        if (!p.Win) try { for (int i = 0; p.Turn == turn; i++) { if (p.Audio.Wait(100)) { a = p.Audio.Result; break; } if (i == 25) Ui.Loading(true); } } catch (Exception e) { Log.Add("voice", e.Message); }
        Ui.Loading(false);
        if (p.Turn != turn) return;
        if (a == null || a.Length < 200)
        {
            if (!p.Win) Log.Add("voice", "Used the Windows voice, because VoiceStudio couldn't speak");
            using (System.Speech.Synthesis.SpeechSynthesizer s = new System.Speech.Synthesis.SpeechSynthesizer())
            {
                MemoryStream m = new MemoryStream(); rate = 22050;
                s.SetOutputToAudioStream(m, new System.Speech.AudioFormat.SpeechAudioFormatInfo((int)rate, System.Speech.AudioFormat.AudioBitsPerSample.Sixteen, System.Speech.AudioFormat.AudioChannel.Mono));
                if (p.Win) try { s.SelectVoice(Cfg.Get("voice", "").Substring(4)); } catch { }
                s.Rate = (int)Math.Round(Math.Log(Cfg.Num("speed", 1, .6, 1.8), 1.12)); s.Speak(p.Text); a = m.ToArray();
            }
        }
        double vol = Cfg.Num("volume", 100, 0, 100) / 100; if (vol < 1) for (int i = 0; i + 1 < a.Length; i += 2) { short v = (short)(BitConverter.ToInt16(a, i) * vol * vol); a[i] = (byte)v; a[i + 1] = (byte)(v >> 8); }
        lock (said) said.Add(new KeyValuePair<DateTime, string>(DateTime.UtcNow, p.Text)); Talking = true; try { Out(a, rate, p, words); } finally { Talking = false; }
    }
    static void Out(byte[] a, uint rate, Part p, int words)
    {
#if TEST
        for (int k = 0; k < a.Length; k += 2) { short v = (short)(BitConverter.ToInt16(a, k) / 400); a[k] = (byte)v; a[k + 1] = (byte)(v >> 8); } // tests stay practically silent
#endif
        IntPtr h; Wave.FMT f = Wave.Pcm(rate);
        if (Wave.waveOutOpen(out h, -1, ref f, IntPtr.Zero, IntPtr.Zero, 0) != 0) { Ui.Speaking(p.Text, words); return; }
        IntPtr d = Marshal.AllocHGlobal(a.Length), hd = Marshal.AllocHGlobal(Wave.HS);
        try
        {
            Marshal.Copy(a, 0, d, a.Length);
            Marshal.StructureToPtr(new Wave.HDR { data = d, len = (uint)a.Length }, hd, false);
            Wave.waveOutPrepareHeader(h, hd, Wave.HS); Wave.waveOutWrite(h, hd, Wave.HS);
            // Word timing: each word gets time in proportion to its length.
            string[] w = p.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            double[] to = new double[w.Length]; double sum = 0; for (int i = 0; i < w.Length; i++) { sum += w[i].Length + 1.5; to[i] = sum; }
            int said = 0;
            while (p.Turn == turn)
            {
                Wave.HDR q1 = (Wave.HDR)Marshal.PtrToStructure(hd, typeof(Wave.HDR)); if ((q1.flags & 1) != 0) break;
                Wave.TIME t = new Wave.TIME { type = 4 }; Wave.waveOutGetPosition(h, ref t, 12);
                int pos = (int)Math.Min(t.value, a.Length - 2) & ~1;
                double at = (double)pos / a.Length * sum; int n = 0; while (n < w.Length && (n == 0 ? 0 : to[n - 1]) <= at) n++;
                if (n != said) { said = n; Ui.Speaking(p.Text, n); }
                double e = 0; int c = 0; for (int i = pos; i < pos + 1200 && i + 1 < a.Length; i += 8) { short v = BitConverter.ToInt16(a, i); e += v * (double)v; c++; }
                Level = c == 0 ? 0 : (float)Math.Min(1, Math.Sqrt(e / c) / 6000);
                Thread.Sleep(15);
            }
            if (p.Turn == turn) Ui.Speaking(p.Text, words);
        }
        finally { Wave.waveOutReset(h); Wave.waveOutUnprepareHeader(h, hd, Wave.HS); Wave.waveOutClose(h); Marshal.FreeHGlobal(d); Marshal.FreeHGlobal(hd); }
    }
}

// Tells Infinity Deck what there is to choose from: voices, microphones and whether the shortcuts are free.
static class Info
{
    static readonly object gate = new object(); public static string Keys = "";
    static int waiting;
    // In the background, one at a time; extra requests while one is waiting are the same request.
    public static void Write() { if (Interlocked.Exchange(ref waiting, 1) == 0) ThreadPool.QueueUserWorkItem(delegate { lock (gate) { waiting = 0; Save(); } }); }
    static void Save()
    {
        try
            {
                string f = Path.Combine(Cfg.Data, "info.json"); Map m; try { m = Json.Parse(File.ReadAllText(f)); } catch { m = new Map(); }
                List<string[]> v = Studio.Voices(); if (v != null) m["voices"] = v.ToArray();
                List<string[]> w = new List<string[]>(); try { using (System.Speech.Synthesis.SpeechSynthesizer s = new System.Speech.Synthesis.SpeechSynthesizer()) foreach (System.Speech.Synthesis.InstalledVoice i in s.GetInstalledVoices()) if (i.Enabled) w.Add(new[] { "win:" + i.VoiceInfo.Name, i.VoiceInfo.Name.Replace("Microsoft ", "").Replace(" Desktop", "") }); } catch { }
                m["windows"] = w.ToArray(); m["mics"] = Mic.Names(); m["studio"] = Studio.Ready; m["keys"] = Keys; File.WriteAllText(f + ".new", Json.Write(m)); File.Copy(f + ".new", f, true);
            }
            catch (Exception e) { Log.Add("settings", e.Message); }
    }
}
