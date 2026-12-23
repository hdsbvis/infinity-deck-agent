// Objects the AI builds inside Infinity Deck's map, part by part. The page reads the file again and again, so you watch it happen.
// Only checked shapes, numbers and colours are written, never code.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media.Imaging;

static class Builder
{
    static readonly object gate = new object(); static volatile bool open;
    static string F { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui", "scenery", "objects.json"); } }
    static List<Map> Load()
    {
        if (!File.Exists(F)) return new List<Map>(); string s = File.ReadAllText(F);
        try { return Json.Parse(s).A("items").Select(delegate(object o) { return Json.AsMap(o); }).ToList(); } catch (Exception) { File.Copy(F, F + ".bad", true); return new List<Map>(); }
    }
    static void Save(List<Map> l)
    {
        Map m = new Map(); m["items"] = l.ToArray(); string t = F + ".new"; Directory.CreateDirectory(Path.GetDirectoryName(F)); File.WriteAllText(t, Json.Write(m), new UTF8Encoding(false));
        for (int i = 0; ; i++) try { if (File.Exists(F)) File.Replace(t, F, null); else File.Move(t, F); return; } catch (IOException) { if (i > 40) throw; Thread.Sleep(25); } catch (UnauthorizedAccessException) { if (i > 40) throw; Thread.Sleep(25); } // the page may be reading it right now
    }
    static double Now { get { return Math.Floor((DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds); } }
    static Map Find(List<Map> l, string name)
    {
        if (name == "") throw new Exception("Say which object with name."); Map m = l.LastOrDefault(delegate(Map x) { return string.Equals(x.S("name"), name, StringComparison.OrdinalIgnoreCase); });
        if (m == null) throw new Exception("There is no object called \"" + name + "\". " + (l.Count == 0 ? "Nothing has been built yet." : "There is: " + string.Join(", ", l.Select(delegate(Map x) { return x.S("name"); }).ToArray()) + ".")); return m;
    }

    // "shade: lathe points=.2,.5/.6,.1 color=#ffcc88 glow=.3"
    static readonly string[] shapes = { "box", "ball", "cylinder", "cone", "ring", "lathe", "tube", "extrude" };
    static double Num(string s, double lo, double hi, string what)
    {
        double v; if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) || double.IsNaN(v) || v < lo || v > hi) throw new Exception(what + " must be a number from " + lo.ToString(CultureInfo.InvariantCulture) + " to " + hi.ToString(CultureInfo.InvariantCulture)); return Math.Round(v, 4);
    }
    static object[] Nums(string s, int n, double lo, double hi, string what)
    {
        string[] p = s.Split(','); if (p.Length == 1 && what == "size") p = new[] { s, s, s }; if (p.Length != n) throw new Exception(what + " needs " + n + " numbers separated by commas"); return p.Select(delegate(string x) { return (object)Num(x, lo, hi, what); }).ToArray();
    }
    static Map Part(string line)
    {
        Match m = Regex.Match(line.Trim(), @"^([^:=]{1,40}):\s*([a-z]+)\b\s*(.*)$", RegexOptions.Singleline); if (!m.Success) throw new Exception("write it as \"name: shape key=value\"");
        string shape = m.Groups[2].Value; if (Array.IndexOf(shapes, shape) < 0) throw new Exception("there is no shape \"" + shape + "\", only " + string.Join(", ", shapes)); Map o = new Map(); o["name"] = m.Groups[1].Value.Trim(); o["shape"] = shape;
        foreach (string w in m.Groups[3].Value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            int i = w.IndexOf('='); if (i < 1) throw new Exception("\"" + w + "\" isn't key=value (no spaces inside a value)"); string k = w.Substring(0, i).ToLowerInvariant(), v = w.Substring(i + 1);
            switch (k)
            {
                case "at": o[k] = Nums(v, 3, -10, 10, k); break;
                case "size": o[k] = Nums(v, 3, .001, 20, k); break;
                case "turn": o[k] = Nums(v, 3, -720, 720, k); break;
                case "color": if (!Regex.IsMatch(v, "^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$")) throw new Exception("color must look like #8a5a2b"); o[k] = v; break;
                case "glow": case "shine": case "metal": o[k] = Num(v, 0, 1, k); break;
                case "alpha": o[k] = Num(v, .05, 1, k); break;
                case "top": o[k] = Num(v, 0, 10, k); break;
                case "round": o[k] = Num(v, 0, 5, k); break;
                case "thick": case "depth": o[k] = Num(v, .001, 10, k); break;
                case "arc": o[k] = Num(v, 1, 360, k); break;
                case "smooth": o[k] = Num(v, 0, 1, k); break;
                case "around": o[k] = Math.Floor(Num(v, 1, 24, k)); break;
                case "mirror": if (!Regex.IsMatch(v, "^[xyz]{1,3}$")) throw new Exception("mirror must be x, y, z or several, such as xz"); o[k] = v; break;
                case "points":
                    {
                        if (shape != "lathe" && shape != "tube" && shape != "extrude") throw new Exception("points only go with lathe, tube and extrude"); int n = shape == "tube" ? 3 : 2; object[] p = v.Split(new[] { '/', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(delegate(string x) { return (object)Nums(x, n, -10, 10, "each point"); }).ToArray();
                        if (p.Length < (shape == "extrude" ? 3 : 2) || p.Length > 120) throw new Exception("give 2 to 120 points (3 or more for extrude)"); if (shape == "lathe" && p.Any(delegate(object q) { return (double)((object[])q)[0] < 0; })) throw new Exception("lathe points are radius,height and the radius can't be negative"); o[k] = p; break;
                    }
                default: throw new Exception("\"" + k + "\" isn't a setting");
            }
        }
        if (!o.ContainsKey("color")) throw new Exception("it needs a color"); bool drawn = shape == "lathe" || shape == "tube" || shape == "extrude"; if (drawn && !o.ContainsKey("points")) throw new Exception(shape + " needs points"); if (!drawn && !o.ContainsKey("size")) throw new Exception(shape + " needs a size");
        o["src"] = Regex.Replace(line.Trim(), @"\s+", " "); return o;
    }

    public static string Do(Map a)
    {
        lock (gate)
        {
            string act = a.S("action").ToLowerInvariant(), name = Regex.Replace(a.S("name").Trim(), @"\s+", " "), note = a.S("note").Trim(); if (name.Length > 40) name = name.Substring(0, 40); if (note.Length > 60) note = note.Substring(0, 60); List<Map> l = Load();
            if (act == "list")
            {
                if (name == "") return l.Count == 0 ? "Nothing has been built yet." : string.Join("\n", l.Select(delegate(Map x) { return x.S("name") + ": " + x.A("parts").Length + " parts, " + x.S("state"); }).ToArray());
                return string.Join("\n", Find(l, name).A("parts").Select(delegate(object p) { return Json.AsMap(p).S("src"); }).ToArray());
            }
            if (act == "remove") { Map r = Find(l, name); Gate.Ask("delete", "Remove the " + r.S("name") + "?", "It disappears from Infinity Deck and can't be brought back.", r.S("name"), "Remove", "Keep it"); l.Remove(r); Save(l); Log.Add("build", "Removed " + r.S("name")); return "Removed."; }
            Map o;
            if (act == "start")
            {
                if (name == "") throw new Exception("Give it a short name."); if (l.Count >= 24) throw new Exception("There are already 24 objects. Ask the user which one to remove.");
                if (l.Any(delegate(Map x) { return string.Equals(x.S("name"), name, StringComparison.OrdinalIgnoreCase); })) throw new Exception("There is already an object called \"" + name + "\". Use add to change it, or start with another name.");
                foreach (Map x in l) if (x.S("state") == "building") x["state"] = "stopped";
                o = new Map(); o["id"] = Guid.NewGuid().ToString("N").Substring(0, 8); o["name"] = name; o["state"] = "building"; o["total"] = Math.Max(1, Math.Min(400, a.I("total", 20))); o["note"] = note; o["beat"] = Now; o["last"] = 0; o["parts"] = new object[0]; l.Add(o); Save(l); open = true; Log.Add("build", "Started " + name); return "Started. " + Window();
            }
            o = Find(l, name); List<Map> parts = o.A("parts").Select(delegate(object p) { return Json.AsMap(p); }).ToList();
            if (act == "finish") { o["state"] = "done"; o["note"] = ""; Save(l); open = false; Log.Add("build", "Finished " + name + ", " + parts.Count + " parts"); return "Finished with " + parts.Count + " parts."; }
            if (act != "add" && act != "drop") throw new Exception("Unknown action. Use start, add, drop, finish, list or remove.");
            string[] lines = a.A("parts").Select(delegate(object p) { return Convert.ToString(p); }).ToArray(); if (lines.Length == 0) throw new Exception("No parts were given."); List<string> bad = new List<string>(); int good = 0, last = o.I("last", 0);
            foreach (string line in lines)
            {
                if (act == "drop") { int n = parts.RemoveAll(delegate(Map p) { return string.Equals(p.S("name"), line.Trim(), StringComparison.OrdinalIgnoreCase); }); if (n == 0) bad.Add("There is no part \"" + line + "\"."); good += n; continue; }
                try
                {
                    Map p = Part(line); int at = parts.FindIndex(delegate(Map q) { return string.Equals(q.S("name"), p.S("name"), StringComparison.OrdinalIgnoreCase); }); if (at < 0 && parts.Count >= 400) throw new Exception("an object can have at most 400 parts");
                    if (at >= 0) { p["k"] = parts[at]["k"]; parts[at] = p; } else { p["k"] = ++last; parts.Add(p); } good++;
                }
                catch (Exception e) { bad.Add("Skipped \"" + (line.Length > 50 ? line.Substring(0, 50) + "..." : line) + "\": " + e.Message + "."); }
            }
            o["parts"] = parts.ToArray(); o["last"] = last; o["state"] = "building"; o["beat"] = Now; if (note != "") o["note"] = note; if (a.I("total", 0) > 0) o["total"] = Math.Min(400, a.I("total", 0)); Save(l); open = true; Log.Add("build", act + " " + good + " in " + name);
            return (act == "drop" ? "Took out " : "Added ") + good + ". It now has " + parts.Count + " parts." + (bad.Count == 0 ? "" : "\n" + string.Join("\n", bad.ToArray()));
        }
    }
    // Brings the deck to the front, so you can watch.
    static string Window()
    {
        Win.W w = Win.All().FirstOrDefault(delegate(Win.W x) { return string.Equals(Path.GetFileName(x.Path ?? ""), "Infinity Deck.exe", StringComparison.OrdinalIgnoreCase); });
        if (w == null) return "Infinity Deck isn't open. Open it with open_app so the user can watch."; Win.Focus(w.H); return "The user can see it now.";
    }
    // The request is over, so nothing may look as if it were still being built.
    public static void Settle(bool stopped)
    {
        if (!open) return; open = false;
        try { lock (gate) { List<Map> l = Load(); bool any = false; foreach (Map o in l) if (o.S("state") == "building") { o["state"] = stopped || o.A("parts").Length == 0 ? "stopped" : "done"; any = true; } if (any) Save(l); } } catch (Exception e) { Log.Add("failed", "build: " + e.Message); }
    }

    // ---- reference pictures ----
    static object Clip()
    {
        if (System.Windows.Forms.Clipboard.ContainsFileDropList()) { System.Collections.Specialized.StringCollection f = System.Windows.Forms.Clipboard.GetFileDropList(); if (f.Count > 0) return f[0]; }
        if (System.Windows.Forms.Clipboard.ContainsImage()) using (Image i = System.Windows.Forms.Clipboard.GetImage()) if (i != null) using (MemoryStream m = new MemoryStream()) { i.Save(m, ImageFormat.Png); return m.ToArray(); }
        return null;
    }
    public static object Look(string p, Func<string, string> full, Regex secret)
    {
        p = p.Trim(); byte[] raw = null; if (p == "" || p.Equals("clipboard", StringComparison.OrdinalIgnoreCase)) { object got = Ui.W.Dispatcher.Invoke((Func<object>)Clip); if (got == null) throw new Exception("There is no picture in the clipboard. Ask the user to copy one, or for its file name."); raw = got as byte[]; p = got as string ?? ""; }
        if (raw == null)
        {
            p = full(p); FileInfo f = new FileInfo(p); if (!f.Exists) throw new Exception("There is no file " + p); if (!Regex.IsMatch(p, @"\.(png|jpe?g|jfif|gif|bmp|webp|tiff?|heic|avif|ico)$", RegexOptions.IgnoreCase)) throw new Exception("That isn't a picture.");
            if (secret.IsMatch(p)) Gate.Ask("private", "Look at this private picture?", "It would be sent to Claude.", p, "Look at it", "Don't look"); if (f.Length > 60000000) throw new Exception("The picture is too large (" + f.Length / 1000000 + " MB)."); raw = File.ReadAllBytes(p);
        }
        Map got1 = Shrink(raw); Log.Add("read", "Looked at " + (p == "" ? "the picture in the clipboard" : p)); return got1;
    }
    // Any picture, turned the right way up and small enough to send.
    public static Map Shrink(byte[] raw)
    {
        MemoryStream png = new MemoryStream(); int turn = 1;
        try { using (MemoryStream s = new MemoryStream(raw)) { BitmapFrame b = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0]; try { BitmapMetadata d = b.Metadata as BitmapMetadata; object v = d == null ? null : d.GetQuery("/app1/ifd/{ushort=274}"); if (v != null) turn = Convert.ToInt32(v); } catch (Exception) { } PngBitmapEncoder e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create((BitmapSource)b)); e.Save(png); } }
        catch (Exception e) { throw new Exception("Windows can't open that picture (" + e.Message + "). A PNG or JPG works."); }
        using (png) using (Bitmap b = new Bitmap(png))
        {
            if (turn == 3) b.RotateFlip(RotateFlipType.Rotate180FlipNone); else if (turn == 6) b.RotateFlip(RotateFlipType.Rotate90FlipNone); else if (turn == 8) b.RotateFlip(RotateFlipType.Rotate270FlipNone); // phone photos
            double k = Math.Min(1, 1400.0 / Math.Max(b.Width, b.Height)); using (Bitmap c = new Bitmap(Math.Max(1, (int)(b.Width * k)), Math.Max(1, (int)(b.Height * k)), PixelFormat.Format24bppRgb)) using (MemoryStream m = new MemoryStream())
            {
                using (Graphics g = Graphics.FromImage(c)) { g.Clear(Color.White); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(b, 0, 0, c.Width, c.Height); }
                EncoderParameters q = new EncoderParameters(1); q.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 86L); c.Save(m, ImageCodecInfo.GetImageEncoders().First(delegate(ImageCodecInfo x) { return x.MimeType == "image/jpeg"; }), q);
                Map r = new Map(); r["type"] = "image"; r["data"] = Convert.ToBase64String(m.ToArray()); r["mimeType"] = "image/jpeg"; return r;
            }
        }
    }
}
