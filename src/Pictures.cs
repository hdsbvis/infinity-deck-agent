// Reference pictures you add with the + button, by pasting or by dropping them on the island. They go along with your next request or answer.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;

class Pic { public string Name, File, Original, Data; public BitmapSource Thumb; }

static class Pics
{
    public const int Max = 6;
    static readonly object gate = new object(); static readonly List<Pic> waiting = new List<Pic>(); static int adding; static string problem = "";
    static string Dir { get { return Path.Combine(Cfg.Data, "pictures"); } }
    public static bool Adding { get { return adding > 0; } }
    public static string Problem { get { return problem; } }
    public static Pic[] Now { get { lock (gate) return waiting.ToArray(); } }
    public static bool Is(string f) { return Regex.IsMatch(f, @"\.(png|jpe?g|jfif|gif|bmp|webp|tiff?|heic|avif|ico)$", RegexOptions.IgnoreCase); }
    public static void Remove(Pic p) { lock (gate) waiting.Remove(p); problem = ""; Ui.Pictures(); }
    public static void Put(IEnumerable<Pic> l) { lock (gate) foreach (Pic p in l) if (waiting.Count < Max && !waiting.Contains(p)) waiting.Add(p); Ui.Pictures(); }
    // Takes the pictures for a request, after the last one has finished loading.
    public static List<Pic> Take()
    {
        for (int i = 0; i < 200 && Adding; i++) { Stop.Check(); Thread.Sleep(50); }
        List<Pic> l; lock (gate) { l = waiting.ToList(); waiting.Clear(); } problem = ""; if (l.Count > 0) { Log.Add("pictures", "Sent " + string.Join(", ", l.Select(delegate(Pic p) { return p.Name; }).ToArray())); Ui.Pictures(); } return l;
    }
    public static string Note(List<Pic> l) { return l.Count == 0 ? "" : "\n[The user attached " + (l.Count == 1 ? "1 picture" : l.Count + " pictures") + " to this message. Files: " + string.Join("; ", l.Select(delegate(Pic p) { return p.Original ?? p.File; }).ToArray()) + "]"; }
    // Each item is a file path or the bytes of a picture.
    public static void Add(IEnumerable<object> items)
    {
        object[] l = items.ToArray(); problem = ""; if (l.Length == 0) return; Interlocked.Increment(ref adding); Ui.Pictures();
        Task.Run((Action)delegate
        {
            try
            {
                foreach (object o in l)
                {
                    string f = o as string, name = f == null ? "Pasted picture" : Path.GetFileName(f);
                    lock (gate) if (waiting.Count >= Max) { problem = "You can add up to " + Max + " pictures at once."; break; }
                    try { Pic p = Make(f == null ? (byte[])o : Read(f)); p.Name = name; p.Original = f; lock (gate) if (waiting.Count < Max) waiting.Add(p); }
                    catch (Exception e) { problem = name + ": " + e.Message; }
                    Ui.Pictures();
                }
            }
            finally { Interlocked.Decrement(ref adding); Ui.Pictures(); }
        });
    }
    static byte[] Read(string f)
    {
        FileInfo i = new FileInfo(f); if (!i.Exists) throw new Exception("That file isn't there any more."); if (!Is(f)) throw new Exception("That isn't a picture."); if (i.Length > 60000000) throw new Exception("The picture is larger than 60 MB."); return File.ReadAllBytes(f);
    }
    static Pic Make(byte[] raw)
    {
        Pic p = new Pic(); try { p.Data = Builder.Shrink(raw).S("data"); } catch (Exception) { throw new Exception("Windows can't open this picture. A PNG or JPG works."); } byte[] small = Convert.FromBase64String(p.Data);
        Directory.CreateDirectory(Dir); p.File = Path.Combine(Dir, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".jpg"); File.WriteAllBytes(p.File, small);
        using (MemoryStream m = new MemoryStream(small)) { BitmapDecoder d = BitmapDecoder.Create(m, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); BitmapSource b = d.Frames[0]; double k = Math.Min(1, 128.0 / Math.Min(b.PixelWidth, b.PixelHeight)); BitmapSource t = new WriteableBitmap(new TransformedBitmap(b, new System.Windows.Media.ScaleTransform(k, k))); t.Freeze(); p.Thumb = t; }
        return p;
    }
    // What a paste or a drop holds. Text wins when both are there, as when copying from a document.
    public static List<object> From(IDataObject d)
    {
        List<object> l = new List<object>(); if (d == null) return l;
        try
        {
            string[] f = d.GetDataPresent(DataFormats.FileDrop) ? d.GetData(DataFormats.FileDrop) as string[] : null; if (f != null) { l.AddRange(f.Where(Is)); return l; }
            if (d.GetDataPresent(DataFormats.UnicodeText)) return l;
            BitmapSource b = d.GetDataPresent(DataFormats.Bitmap) ? d.GetData(DataFormats.Bitmap) as BitmapSource : null;
            if (b != null) { PngBitmapEncoder e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(b, System.Windows.Media.PixelFormats.Bgr24, null, 0))); using (MemoryStream m = new MemoryStream()) { e.Save(m); l.Add(m.ToArray()); } }
        }
        catch (Exception e) { Log.Add("pictures", e.Message); }
        return l;
    }
    public static List<object> Clipboard1() { try { return From(Clipboard.GetDataObject()); } catch (Exception) { return new List<object>(); } }
    public static void Say(string s) { problem = s; Ui.Pictures(); }
    // The small copies are only needed for a while.
    public static void Tidy() { try { if (Directory.Exists(Dir)) foreach (string f in Directory.GetFiles(Dir, "*.jpg")) if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-30)) File.Delete(f); } catch (Exception) { } }
}
