// The island: a small always-on-top pill in the Thread design. It never takes focus unless you choose to type.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

class Step { public string Text; public int Status; } // 0 to do, 1 now, 2 done, 3 failed

// Safe to call from any thread.
static class Ui
{
    public static IslandWindow W;
    static void Do(Action a) { if (W != null) W.Dispatcher.BeginInvoke(DispatcherPriority.Normal, a); }
    public static void State(string s, string title) { Do(delegate { W.SetState(s, title); }); }
    public static void Heard(string raw, string fixedText) { Do(delegate { W.SetHeard(raw, fixedText); }); }
    public static void Steps(List<Step> l) { Do(delegate { W.SetSteps(l); }); }
    public static void Speaking(string text, int words) { Do(delegate { W.SetSpeech(text, words); }); }
    public static void Finish(string state, string title, string body) { Do(delegate { W.SetEnd(state, title, body); }); }
    public static void Ask(Approval a) { Do(delegate { W.SetApproval(a); }); }
    public static void Notice(string t, string d) { Do(delegate { W.SetNotice(t, d); }); }
    public static void Hearing(bool on) { Do(delegate { W.SetHearing(on); }); }
    public static void Listening(bool on) { Do(delegate { W.SetListening(on); }); }
    public static void Asked() { Do(delegate { W.SetApproval(null); }); }
    public static void Loading(bool on) { Do(delegate { W.SetLoading(on); }); }
    public static void Apply() { Do(delegate { W.Apply(); }); }
    public static void Quit() { Do(delegate { W.Close(); }); }
    // Asks you to choose one of these; null when it is none of them.
    public static string Choose(string question, string[] options) { return Questions.Ask(question, options, false); }
    public static void Question(Question q) { Do(delegate { W.SetQuestion(q); }); }
    public static void Pictures() { Do(delegate { W.Pictures(); }); }
    public static void Sent(Pic[] l) { Do(delegate { W.SetSent(l); }); }
    public static void Type() { Do(delegate { W.OpenType(); }); }
}

class IslandWindow : Window
{
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int t, uint f);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(POINT p, uint f);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MI i);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetCurrentInputMessageSource(out SRC s);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr h, uint a);
    [StructLayout(LayoutKind.Sequential)] struct SRC { public int device, origin; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int l, t, r, b; }
    [StructLayout(LayoutKind.Sequential)] struct MI { public int size; public RECT mon, work; public uint flags; }

    static Brush B(string c) { Brush b = (Brush)new BrushConverter().ConvertFromString(c); b.Freeze(); return b; }
    static Brush Mint, Ink, Green, Rust, Red, Soft, Soft2, White, Field, Dim; // filled by Paint()
    // pill, text, line, approval, error, text on buttons
    static readonly Dictionary<string, string[]> themes = new Dictionary<string, string[]> {
        { "mint", new[] { "D9E8E1", "123A31", "0D6A55", "A8451A", "A82A3C", "FFFFFF" } }, { "pine", new[] { "12332B", "DDF0E7", "7FE0BE", "F0A36B", "FF9A9A", "12231E" } },
        { "sky", new[] { "D6E4F5", "14304F", "1F5FB0", "A8451A", "A82A3C", "FFFFFF" } }, { "night", new[] { "1B2440", "E3E9FA", "9DB4FF", "F5B065", "FF9A9A", "141A30" } },
        { "rose", new[] { "F6DADF", "4D1B2A", "A82E52", "8F4A00", "A01830", "FFFFFF" } }, { "plum", new[] { "35183A", "FBE6F1", "FF9FCB", "FFC06B", "FF9A9A", "2A1030" } },
        { "sand", new[] { "F0E2C8", "46331A", "8A5A12", "A23A1A", "A0283A", "FFFFFF" } } };
    double size = 1; string side = "center"; bool mainOnly;
    static void Paint()
    {
        string t = Cfg.Get("theme", "mint");
        if (t == "auto") t = Convert.ToString(Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1)) == "0" ? "pine" : "mint";
        string[] c; if (!themes.TryGetValue(t, out c)) c = themes["mint"]; bool dark = c[5] != "FFFFFF";
        Mint = B("#" + c[0]); Ink = B("#" + c[1]); Green = B("#" + c[2]); Rust = B("#" + c[3]); Red = B("#" + c[4]); White = B("#" + c[5]);
        Soft = B("#18" + c[1]); Soft2 = B("#28" + c[1]); Dim = B((dark ? "#8C" : "#80") + c[1]); Field = dark ? B("#1F" + c[1]) : White;
    }
    // Reads every look-and-place setting again. Used at the start and whenever you change one in Infinity Deck.
    public void Apply()
    {
        Paint(); size = Cfg.Num("size", 1, .8, 1.5); side = Cfg.Get("side", "center"); mainOnly = Cfg.Get("screen", "follow") == "main"; calm = Cfg.On("calm", false) || !SystemParameters.ClientAreaAnimation;
        Foreground = Ink; shell.Background = Mint; shell.LayoutTransform = new ScaleTransform(size, size); Width = 500 * size; Height = 640 * size;
        shell.HorizontalAlignment = side == "left" ? HorizontalAlignment.Left : side == "right" ? HorizontalAlignment.Right : HorizontalAlignment.Center; shell.Margin = new Thickness(side == "left" ? 16 : 0, 10, side == "right" ? 16 : 0, 0);
        tools.Children.Clear(); tools.Children.Add(IconButton("M1,3 H15 V13 H1 Z M4,6 H5 M7.5,6 H8.5 M11,6 H12 M4.5,10 H11.5", "Type instead", delegate { OpenType(); })); tools.Children.Add(IconButton("M3,8 H3.1 M8,8 H8.1 M13,8 H13.1", "Menu", delegate { Show1(View == "menu" ? "" : "menu"); }));
        icon.Wake(); if (hwnd != IntPtr.Zero && View != "type") Refresh(); monitor = IntPtr.Zero;
    }
    const double Wide = 440;

    public string State = "idle", Title1 = "", View = "";
    string heard = "", endBody = "", speech = ""; int said; List<Step> steps; Approval ask; DateTime askAt;
    Question question;
    readonly List<string[]> history = new List<string[]>();
    readonly Border shell; readonly StackPanel body; readonly TextBlock title; readonly StackPanel tools; readonly ThreadIcon icon; readonly DockPanel bar; readonly Border face; readonly DispatcherTimer peek, leave;
    readonly DispatcherTimer watch, rest; readonly List<Run> runs = new List<Run>(); TextBox input;
    IntPtr hwnd, back, monitor, wantMonitor; DateTime wantSince; int lastOrigin; DateTime lastUp;
    double w = 62, h = 46, vw, vh, tw = 62, th = 46; bool hover, through, moving; TimeSpan last; bool calm;

    public IslandWindow()
    {
        Paint(); base.Title = "Infinity Deck agent"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ShowInTaskbar = false; ShowActivated = false;
        Topmost = true; ResizeMode = ResizeMode.NoResize; Width = 500; Height = 640; WindowStartupLocation = WindowStartupLocation.Manual; Left = 0; Top = 0;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 14.5; Foreground = Ink; TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display); UseLayoutRounding = true;
        shell = new Border { Background = Mint, CornerRadius = new CornerRadius(23), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 0, 0), Width = w, Height = h, ClipToBounds = true };
        icon = new ThreadIcon { Width = 34, Height = 34, Margin = new Thickness(14, 0, 11, 0), VerticalAlignment = VerticalAlignment.Center };
        title = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300, Margin = new Thickness(0, 0, 14, 0) };
        tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0) };
        bar = new DockPanel { Height = 46, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent, LastChildFill = true };
        face = new Border { Background = Brushes.Transparent, Child = icon }; DockPanel.SetDock(face, Dock.Left); DockPanel.SetDock(tools, Dock.Right); bar.Children.Add(face); bar.Children.Add(tools); bar.Children.Add(title);
        bar.MouseLeftButtonUp += delegate { Tap(); };
        body = new StackPanel { Margin = new Thickness(59, 48, 20, 16), Width = Wide - 79, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        Grid g = new Grid(); g.Children.Add(body); g.Children.Add(bar); shell.Child = g;
        Grid root = new Grid();
        root.Children.Add(shell); Content = root;
        shell.Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 5, Direction = 270, Opacity = .28, Color = Color.FromRgb(18, 50, 43) };
        // Resting the pointer on the icon opens the box. It closes again when you leave.
        peek = new DispatcherTimer(TimeSpan.FromMilliseconds(260), DispatcherPriority.Input, delegate { peek.Stop(); if (face.IsMouseOver) Peek(); }, Dispatcher); peek.Stop();
        leave = new DispatcherTimer(TimeSpan.FromMilliseconds(450), DispatcherPriority.Input, delegate { leave.Stop(); if (View == "peek" && !hover) Show1(""); }, Dispatcher); leave.Stop();
        face.MouseEnter += delegate { peek.Stop(); peek.Start(); }; face.MouseLeave += delegate { peek.Stop(); };
        shell.MouseEnter += delegate { leave.Stop(); hover = true; Refresh(); };
        shell.MouseLeave += delegate { Left1(); };
        shell.AllowDrop = true;
        DragEventHandler over = delegate(object s, DragEventArgs e) { e.Effects = ask == null && (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Bitmap)) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; if (e.Effects != DragDropEffects.None) { leave.Stop(); if (View == "" && question == null) Show1("peek"); if (!dropping) { dropping = true; Refresh(); } } };
        shell.PreviewDragEnter += over; shell.PreviewDragOver += over;
        shell.PreviewDragLeave += delegate { if (dropping) { dropping = false; Refresh(); } if (View == "peek") { leave.Stop(); leave.Start(); } };
        shell.PreviewDrop += delegate(object s, DragEventArgs e) { e.Handled = true; dropping = false; if (ask == null) Dropped(e.Data); };
        watch = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Input, delegate { Watch(); }, Dispatcher);
        rest = new DispatcherTimer(TimeSpan.FromSeconds(6), DispatcherPriority.Background, delegate { Rest(); }, Dispatcher); rest.Stop();
        Deactivated += delegate { if (View == "type" && !picking) Show1(""); };
        SourceInitialized += delegate
        {
            hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(hwnd).AddHook(Hook);
            SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) | 0x08000000 | 0x80 | 0x20); through = true; // no-activate, tool window (all virtual desktops), click-through
        };
        Apply(); Loaded += delegate { Refresh(); Watch(); };
        CompositionTarget.Rendering += Frame;
    }

    IntPtr Hook(IntPtr h1, int m, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (m == 0x202) { SRC s; lastOrigin = GetCurrentInputMessageSource(out s) ? s.origin : 0; lastUp = DateTime.UtcNow; }
        if (m == 0x21 && View != "type") { handled = true; return new IntPtr(3); } // MA_NOACTIVATE
        return IntPtr.Zero;
    }
    // A real press of the mouse, not one made by a program.
    bool RealClick() { return lastOrigin != 2 && (DateTime.UtcNow - lastUp).TotalMilliseconds < 500; }

    // ---- state, always on the UI thread ----
    public void SetState(string s, string t)
    {
        State = s; Title1 = t; endBody = ""; if (View == "peek" && s != "idle") View = ""; if (s == "idle") sent = new Pic[0];
        if (s == "listening") { heard = ""; steps = null; speech = ""; View = ""; }
        if (s == "idle" || s == "listening" || s == "thinking" && t == "Thinking") notices.Clear();
        if (s == "idle" || s == "thinking") { steps = null; speech = ""; if (s == "idle") heard = ""; }
        Refresh();
    }
    public void SetHeard(string raw, string fix)
    {
        heard = raw == fix || fix == "" ? raw : raw + "\n" + fix; history.Add(new[] { "You", fix == "" ? raw : fix }); Trim1(); Refresh();
    }
    void Trim1() { while (history.Count > 8) history.RemoveAt(0); }
    public void SetSteps(List<Step> l) { steps = l; if (l != null && ask == null) { State = "working"; if (Title1 == "Thinking") Title1 = "Working"; } Refresh(); }
    public void SetSpeech(string t, int n)
    {
        if (t != speech || runs.Count == 0) { if (t != speech) { history.Add(new[] { "Agent", t }); Trim1(); } speech = t; said = n; if (State != "working") { State = "speaking"; Title1 = "Speaking"; } Refresh(); }
        said = n; for (int i = 0; i < runs.Count; i++) runs[i].Foreground = i < n ? Ink : Dim;
    }
    public void SetLoading(bool on) { if (State != "speaking") return; string t = on ? "Loading the voice" : "Speaking"; if (Title1 != t) { Title1 = t; Refresh(); } }
    public void SetEnd(string s, string t, string b) { State = s; Title1 = t; endBody = b ?? ""; steps = s == "error" ? steps : null; speech = ""; lastEnd = DateTime.UtcNow; Refresh(); rest.Stop(); rest.Start(); }
    public void SetApproval(Approval a) { ask = a; askAt = DateTime.UtcNow; hears = false; parses = false; if (a != null) View = ""; else if (State == "speaking") { State = "working"; Title1 = "Working"; speech = ""; } Refresh(); }
    bool hears, parses; public void SetHearing(bool on) { if (parses != on) { parses = on; if (ask != null || question != null && View != "type") Refresh(); } }
    readonly List<string> notices = new List<string>();
    public void SetListening(bool on) { if (hears != on) { hears = on; if (ask != null || question != null && View != "type") Refresh(); } }
    // "Tell me" mode: what was done without asking stays visible until the next request.
    public void SetNotice(string t, string d) { d = d.Replace("\r", "").Replace("\n", " "); notices.Add(t + (d == "" ? "" : ": " + (d.Length > 160 ? d.Substring(0, 160) + "..." : d))); while (notices.Count > 3) notices.RemoveAt(0); Refresh(); }
    public void SetQuestion(Question q) { question = q; hears = parses = false; if (q != null) View = ""; else if (View == "type") Show1(""); if (q == null && State == "speaking") { State = "working"; Title1 = "Working"; speech = ""; } Refresh(); }
    void Rest() { rest.Stop(); if (hover || View != "" || ask != null || question != null) return; if (State == "done" || State == "error") { if (State == "error" && endBody != "") { if ((DateTime.UtcNow - lastEnd).TotalSeconds < 14) { rest.Start(); return; } } SetState("idle", ""); } }
    DateTime lastEnd = DateTime.UtcNow;
    void Show1(string v) { bool typing = View == "type"; View = v; if (typing && v != "type") EndType(); Refresh(); }

    void Tap()
    {
        if (ask != null) return; if (question != null) { if (View == "") Agent.Talk(); return; }
        if (View == "peek") View = ""; if (View != "") { Show1(""); return; }
        if (State == "working" || State == "thinking") return;
        Agent.Talk();
    }
    public void OpenType()
    {
        if (ask != null || View == "type") return; if (question != null) { question.Typing = true; Speaker.Silence(); Mic.Cancel(); }
        back = GetForegroundWindow(); View = "type"; Refresh();
        SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) & ~0x08000000 & ~0x20); through = false;
        Activate(); Dispatcher.BeginInvoke(DispatcherPriority.Input, (Action)delegate { if (input != null) Keyboard.Focus(input); });
    }
    // ---- the box with the + button ----
    bool dropping, picking, more; string draft = ""; Pic[] sent = new Pic[0]; FrameworkElement extra;
    void Left1() { hover = false; Refresh(); rest.Stop(); rest.Start(); if (View == "peek") { leave.Stop(); leave.Start(); } }
    void Peek() { if (Cfg.On("peek", true) && View == "" && ask == null && question == null && (State == "idle" || State == "done" || State == "error")) Show1("peek"); }
    public void SetSent(Pic[] l) { sent = l; Refresh(); }
    public void Pictures() { Refresh(); }
    public void Dropped(IDataObject d)
    {
        try { string[] f = d.GetDataPresent(DataFormats.FileDrop) ? d.GetData(DataFormats.FileDrop) as string[] : null; if (Cfg.Deck && f != null && Array.Exists(f, Decor.Is)) { if (View != "") Show1(""); Decor.Add(f); return; } } catch (Exception e) { Log.Add("model", e.Message); }
        List<object> l = Pics.From(d); OpenType();
        if (l.Count > 0) Pics.Add(l); else Pics.Say("That isn't a picture " + (Cfg.Deck ? "or a 3D model " : "") + "I can use. From a website, copy the picture and paste it here.");
    }
    void Paste() { List<object> l = Pics.Clipboard1(); OpenType(); if (l.Count > 0) Pics.Add(l); else Pics.Say("There is no picture in the clipboard. Copy one first."); }
    void Choose() { Choose(false); }
    void Choose(bool model)
    {
        OpenType(); if (View != "type" || picking) return; picking = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
        {
            try
            {
                Microsoft.Win32.OpenFileDialog f = new Microsoft.Win32.OpenFileDialog { Title = model ? "Choose a 3D model" : "Choose reference pictures", Multiselect = true, Filter = model ? "3D models|*.glb;*.gltf;*.obj;*.stl;*.ply;*.3mf;*.zip" : "Pictures|*.png;*.jpg;*.jpeg;*.jfif;*.webp;*.gif;*.bmp;*.tif;*.tiff;*.heic;*.avif" };
                bool ok = f.ShowDialog(this) == true; if (ok && model) { if (Array.Exists(f.FileNames, Decor.Is)) { picking = false; Show1(""); Decor.Add(f.FileNames); } } else if (ok) { List<object> l = new List<object>(); foreach (string n in f.FileNames) l.Add(n); Pics.Add(l); }
            }
            finally { picking = false; if (View == "type") { Activate(); if (input != null) Keyboard.Focus(input); } }
        });
    }
    void SendDraft()
    {
        string v = draft.Trim(); if (v == "") { if (Pics.Now.Length == 0 && !Pics.Adding) return; v = question != null ? "Here is a picture." : "Look at this."; }
        draft = ""; Show1(""); Agent.Submit(v);
    }
    static System.Windows.Shapes.Path Glyph(string d, Brush b) { return new System.Windows.Shapes.Path { Data = Geometry.Parse(d), Stroke = b, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 18, Height = 18 }; }
    static void Name1(DependencyObject o, string s) { System.Windows.Automation.AutomationProperties.SetName(o, s); }
    UIElement Thumb(Pic p, double s, bool canRemove)
    {
        Grid g = new Grid { Width = s, Height = s, Margin = new Thickness(0, 0, 7, 7), ToolTip = p.Name }; Name1(g, p.Name);
        g.Children.Add(new Border { CornerRadius = new CornerRadius(10), Background = new ImageBrush(p.Thumb) { Stretch = Stretch.UniformToFill } });
        if (canRemove)
        {
            System.Windows.Shapes.Path x = Glyph("M5,5 L13,13 M13,5 L5,13", Mint); x.Width = x.Height = 18; Button b = new Button { Content = x, Background = Ink, Padding = new Thickness(1), Cursor = Cursors.Hand, Template = Tpl(10), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 3, 3, 0) };
            Name1(b, "Remove " + p.Name); b.Click += delegate { Pics.Remove(p); }; g.Children.Add(b);
        }
        return g;
    }
    void Pick(string path, string text, string hint, Panel to, Action a)
    {
        StackPanel r = new StackPanel { Orientation = Orientation.Horizontal }; r.Children.Add(Glyph(path, Ink)); r.Children.Add(new TextBlock { Text = text, Margin = new Thickness(13, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }); if (hint != "") r.Children.Add(new TextBlock { Text = hint, Opacity = .72, FontSize = 13, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        Button b = new Button { Content = r, Background = Brushes.Transparent, Foreground = Ink, Padding = new Thickness(13, 8, 12, 8), Cursor = Cursors.Hand, Template = Tpl(12), HorizontalContentAlignment = HorizontalAlignment.Left }; Name1(b, text); b.Click += delegate { a(); };
        b.MouseEnter += delegate { b.Background = Soft; }; b.MouseLeave += delegate { b.Background = Brushes.Transparent; }; to.Children.Add(b);
    }
    void Fit() { body.Measure(new Size(Wide, 2000)); th = Math.Min(600, body.DesiredSize.Height); moving = true; }
    void BuildBox(bool live)
    {
        StackPanel box = new StackPanel(); Pic[] have = Pics.Now;
        if (have.Length > 0) { WrapPanel t = new WrapPanel { Margin = new Thickness(11, 11, 4, 0) }; foreach (Pic p in have) t.Children.Add(Thumb(p, 60, true)); box.Children.Add(t); }
        DockPanel line = new DockPanel { Margin = new Thickness(6) };
        Button plus = new Button { Content = Glyph("M9,3.5 V14.5 M3.5,9 H14.5", Ink), Background = Soft2, Padding = new Thickness(8), Cursor = Cursors.Hand, Template = Tpl(17), VerticalAlignment = VerticalAlignment.Bottom }; Name1(plus, Cfg.Deck ? "Add pictures or 3D models" : "Add pictures"); plus.Click += delegate { Choose(); };
        plus.MouseEnter += delegate { if (!more) { more = true; if (extra != null) { extra.Visibility = Visibility.Visible; Fit(); } } };
        Button mic = new Button { Content = Glyph("M9,2 A2.5,2.5 0 0 1 11.5,4.5 V8 A2.5,2.5 0 0 1 6.5,8 V4.5 A2.5,2.5 0 0 1 9,2 Z M4,8 A5,5 0 0 0 14,8 M9,13 V16", White), Background = Green, Padding = new Thickness(8), Cursor = Cursors.Hand, Template = Tpl(17), VerticalAlignment = VerticalAlignment.Bottom }; Name1(mic, "Talk"); mic.Click += delegate { if (draft.Trim() != "") SendDraft(); else { Show1(""); Agent.Talk(); } };
        object voice = mic.Content, arrow = Glyph("M9,15 V3.5 M4,8.5 L9,3.5 L14,8.5", White); Action swap = delegate { bool t = draft.Trim() != ""; mic.Content = t ? arrow : voice; Name1(mic, t ? "Send" : "Talk"); }; swap();
        DockPanel.SetDock(plus, Dock.Left); DockPanel.SetDock(mic, Dock.Right); line.Children.Add(plus); line.Children.Add(mic);
        TextBlock hint = new TextBlock { Text = dropping ? "Drop it here" : have.Length > 0 ? "What should I do with " + (have.Length == 1 ? "it?" : "them?") : question != null ? "Type your answer" : "Ask, or add a picture", Opacity = .72, Margin = new Thickness(12, 7, 8, 7), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false }; Grid mid = new Grid { Background = Brushes.Transparent }; mid.Children.Add(hint);
        if (live)
        {
            input = new TextBox { Text = draft, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Ink, CaretBrush = Green, FontSize = 14.5, TextWrapping = TextWrapping.Wrap, MaxHeight = 120, MaxLength = 8000, Margin = new Thickness(10, 7, 8, 7), VerticalAlignment = VerticalAlignment.Center }; Name1(input, "Your request"); TextBox me = input; me.CaretIndex = draft.Length; hint.Visibility = draft == "" ? Visibility.Visible : Visibility.Collapsed;
            me.TextChanged += delegate { draft = me.Text; swap(); hint.Visibility = draft == "" ? Visibility.Visible : Visibility.Collapsed; };
            me.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; Show1(""); }
                else if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { e.Handled = true; SendDraft(); }
                else if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control) { List<object> l = Pics.Clipboard1(); if (l.Count > 0) { e.Handled = true; Pics.Add(l); } }
            };
            me.SizeChanged += delegate { if (View == "type") Fit(); }; mid.Children.Add(me);
        }
        else { mid.Cursor = Cursors.IBeam; if (draft != "") { hint.Text = draft; hint.Opacity = 1; hint.TextTrimming = TextTrimming.CharacterEllipsis; hint.MaxHeight = 22; } mid.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; OpenType(); }; }
        line.Children.Add(mid); box.Children.Add(line);
        body.Children.Add(new Border { Background = dropping ? Soft2 : Field, BorderBrush = dropping ? Green : Soft2, BorderThickness = new Thickness(dropping ? 2 : 1), CornerRadius = new CornerRadius(23), Margin = new Thickness(-39, 4, 0, 0), Child = box });
        if (Pics.Adding) body.Children.Add(Text("Adding your picture", .75)); else if (Pics.Problem != "") { TextBlock w1 = Text(Pics.Problem, 1); w1.Foreground = Red; w1.Margin = new Thickness(-25, 8, 0, 2); body.Children.Add(w1); }
        StackPanel rows = new StackPanel { Margin = new Thickness(-39, 6, 0, -4), Visibility = !live || more ? Visibility.Visible : Visibility.Collapsed }; extra = rows;
        Pick("M2,3.5 H16 V14.5 H2 Z M2,12 L6.5,8 L10,11.5 L12,9.5 L16,13 M11.5,6.5 H11.6", "Upload pictures", "for the agent", rows, Choose);
        Pick("M6,3.5 H3.5 V16 H14.5 V3.5 H12 M6,2 H12 V5 H6 Z", "Paste from the clipboard", live ? "Ctrl+V" : "", rows, Paste);
        if (Cfg.Deck) Pick("M9,2 L15.5,5.5 V12.5 L9,16 L2.5,12.5 V5.5 Z M2.5,5.5 L9,9 L15.5,5.5 M9,9 V16", "Add a 3D model", "to the map", rows, delegate { Choose(true); }); body.Children.Add(rows);
    }
    void EndType()
    {
        SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) | 0x08000000);
        if (GetForegroundWindow() == hwnd && back != IntPtr.Zero) SetForegroundWindow(back);
    }

    // ---- drawing ----
    TextBlock Text(string s, double opacity) { return new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, Opacity = opacity, LineHeight = 21, Margin = new Thickness(0, 0, 0, 6) }; }
    Button Btn(string s, Brush bg, Brush fg, Action a)
    {
        Button b = new Button { Content = s, Background = bg, Foreground = fg, Padding = new Thickness(15, 6, 15, 7), Margin = new Thickness(0, 0, 8, 0), Cursor = Cursors.Hand, Template = Tpl(16), FontSize = 14 };
        b.Click += delegate { a(); }; return b;
    }
    static ControlTemplate Tpl(double r)
    {
        FrameworkElementFactory f = new FrameworkElementFactory(typeof(Border), "b"), c = new FrameworkElementFactory(typeof(ContentPresenter));
        f.SetValue(Border.CornerRadiusProperty, new CornerRadius(r)); f.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        c.SetBinding(FrameworkElement.MarginProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        c.SetBinding(FrameworkElement.HorizontalAlignmentProperty, new System.Windows.Data.Binding("HorizontalContentAlignment") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        f.AppendChild(c); ControlTemplate t = new ControlTemplate(typeof(Button)) { VisualTree = f };
        Trigger o = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true }; o.Setters.Add(new Setter(UIElement.OpacityProperty, .82, "b")); t.Triggers.Add(o); return t;
    }
    Button IconButton(string path, string name, Action a)
    {
        System.Windows.Shapes.Path p = new System.Windows.Shapes.Path { Data = Geometry.Parse(path), Stroke = Ink, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 16, Height = 16 };
        Button b = new Button { Content = p, Background = Brushes.Transparent, Padding = new Thickness(7), Cursor = Cursors.Hand, Template = Tpl(15) };
        System.Windows.Automation.AutomationProperties.SetName(b, name); b.Click += delegate { a(); }; return b;
    }
    void Refresh()
    {
        string st = ask != null ? "approval" : question != null ? "approval" : State;
        icon.State = (ask != null || question != null) && hears ? "listening" : st; icon.Color = st == "approval" ? Rust : st == "error" ? Red : Green;
        string t = ask != null ? ask.Title : question != null ? (question.Text.Length > 36 ? "Question for you" : question.Text) : View == "type" || View == "peek" ? "What can I do?" : View == "menu" ? "Infinity Deck agent" : State == "idle" ? (hover ? "Click to talk" : Pics.Now.Length == 1 ? "1 picture added" : Pics.Now.Length > 1 ? Pics.Now.Length + " pictures added" : "") : Title1;
        title.Text = t; title.TextWrapping = TextWrapping.NoWrap;
        bool typing = input != null && input.IsKeyboardFocusWithin; int caret = typing ? input.CaretIndex : 0; body.Children.Clear(); runs.Clear(); input = null; extra = null; if (View != "type") more = false;
        if (ask != null) BuildAsk(); else if (question != null && View != "type") BuildQuestion(); else if (View == "type") BuildType(); else if (View == "peek") BuildBox(false); else if (View == "menu") BuildMenu(); else BuildWork();
        bool full = body.Children.Count > 0;
        body.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        title.Visibility = t == "" ? Visibility.Collapsed : Visibility.Visible;
        tools.Visibility = (hover || full) && ask == null ? Visibility.Visible : Visibility.Collapsed;
        if (full) { body.Measure(new Size(Wide, 2000)); tw = Wide; th = Math.Min(600, body.DesiredSize.Height); title.MaxWidth = tools.Visibility == Visibility.Visible ? 290 : 360; }
        else
        {
            title.MaxWidth = 300; title.Measure(new Size(400, 46)); tools.Measure(new Size(200, 46));
            tw = t == "" ? 62 : 59 + title.DesiredSize.Width + (tools.Visibility == Visibility.Visible ? tools.DesiredSize.Width : 4); th = 46;
        }
        if (typing && input != null) { input.CaretIndex = Math.Min(caret, input.Text.Length); Keyboard.Focus(input); }
        moving = true;
    }
    void BuildAsk()
    {
        Approval a = ask; body.Children.Add(Text(a.Body, 1));
        if (a.Detail != "")
            body.Children.Add(new Border { Background = Soft, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 2, 0, 4), Child = new ScrollViewer { MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new TextBlock { Text = a.Detail, FontFamily = new FontFamily("Consolas"), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 7, 10, 8) } } });
        if (a.ByVoice) body.Children.Add(Text(parses ? "Understanding what you said." : hears ? "Listening. Say yes or no." : "You can say yes or no.", hears ? 1 : .75));
        StackPanel r = Row();
        r.Children.Add(Btn(a.No, Soft2, Ink, delegate { a.Answer(false); }));
        // Saying yes needs a real mouse press, a moment after the question appeared.
        r.Children.Add(Btn(a.Yes, Rust, White, delegate { if (RealClick() && (DateTime.UtcNow - askAt).TotalMilliseconds > 500) a.Answer(true); }));
        body.Children.Add(r);
    }
    static StackPanel Row() { return new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) }; }
    void BuildQuestion()
    {
        Question q = question; if (q.Text.Length > 36) body.Children.Add(Text(q.Text, 1)); if (Cfg.On("followup", true)) body.Children.Add(Text(parses ? "Understanding what you said." : hears ? "Listening. Go ahead." : q.Options.Length > 0 ? "Say it, type it or choose." : "Say it or type it.", hears ? 1 : .75));
        foreach (string o in q.Options) { string v = o; Button b = Btn(o, Soft2, Ink, delegate { q.Answer(v); }); b.Margin = new Thickness(0, 0, 0, 6); b.HorizontalContentAlignment = HorizontalAlignment.Left; body.Children.Add(b); }
        Item("Type an answer", delegate { OpenType(); }); Item(q.Free && q.Options.Length == 0 ? "Skip this question" : "None of these", delegate { q.Answer(null); });
    }
    void BuildWork()
    {
        if (heard != "" && State != "listening" && State != "idle")
        {
            string[] two = heard.Split('\n');
            if (two.Length > 1) { TextBlock x = Text("", .75); x.Inlines.Add(new Run(two[0]) { TextDecorations = TextDecorations.Strikethrough }); x.Inlines.Add(new Run("  " + two[1]) { FontWeight = FontWeights.SemiBold }); body.Children.Add(x); }
            else if (two[0] != Title1) body.Children.Add(Text(two[0], .75));
        }
        if (sent.Length > 0 && (State == "thinking" || State == "working")) { WrapPanel t = new WrapPanel { Margin = new Thickness(0, 2, 0, 2) }; foreach (Pic p in sent) t.Children.Add(Thumb(p, 44, false)); body.Children.Add(t); }
        if (steps != null && steps.Count > 0)
        {
            int done = 0;
            foreach (Step s in steps)
            {
                if (s.Status == 2) done++;
                DockPanel r = new DockPanel { Margin = new Thickness(0, 2, 0, 3), Opacity = s.Status == 0 ? .55 : 1 };
                System.Windows.Shapes.Path p = new System.Windows.Shapes.Path { Width = 16, Height = 16, Margin = new Thickness(0, 2, 9, 0), VerticalAlignment = VerticalAlignment.Top, Stroke = s.Status == 3 ? Red : Green, StrokeThickness = 2.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
                    Data = Geometry.Parse(s.Status == 2 ? "M3,8.5 L6.5,12 L13,4.5" : s.Status == 3 ? "M4,4 L12,12 M12,4 L4,12" : s.Status == 1 ? "M8,3 A5,5 0 1 1 3,8" : "M8,3 A5,5 0 1 1 7.99,3") };
                r.Children.Add(p); r.Children.Add(new TextBlock { Text = s.Text, TextWrapping = TextWrapping.Wrap, FontWeight = s.Status == 1 ? FontWeights.SemiBold : FontWeights.Normal }); body.Children.Add(r);
            }
            double wide = Wide - 79;
            Grid g = new Grid { Height = 5, Margin = new Thickness(0, 9, 0, 6), HorizontalAlignment = HorizontalAlignment.Left, Width = wide };
            g.Children.Add(new Border { Background = Soft2, CornerRadius = new CornerRadius(2.5) });
            g.Children.Add(new Border { Background = State == "error" ? Red : Green, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(5, wide * done / steps.Count) }); body.Children.Add(g);
        }
        if (speech != "" && (State == "speaking" || State == "working"))
        {
            TextBlock x = Text("", 1); string[] ws = speech.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < ws.Length; i++) { Run r = new Run(ws[i] + " ") { Foreground = i < said ? Ink : Dim }; runs.Add(r); x.Inlines.Add(r); }
            body.Children.Add(x);
        }
        foreach (string n in notices) if (State != "idle") body.Children.Add(new Border { Background = Soft, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 2, 0, 5), Child = new TextBlock { Text = n, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 6, 10, 7) } });
        if (endBody != "") body.Children.Add(Text(endBody, 1));
        if (State == "working" || State == "thinking") { StackPanel r = Row(); r.Children.Add(Btn("Stop", Soft2, Ink, delegate { Stop.Halt(); })); Button c = Btn("Interrupt and talk", Soft2, Ink, delegate { Agent.Talk(); }); c.Margin = new Thickness(8, 0, 0, 0); r.Children.Add(c); body.Children.Add(r); }
        else if (State == "speaking" && body.Children.Count > 0) { StackPanel r = Row(); r.Children.Add(Btn("Stop speaking", Soft2, Ink, delegate { Speaker.Silence(); })); body.Children.Add(r); }
        else if (State == "error") { StackPanel r = Row(); r.Children.Add(Btn("Close", Soft2, Ink, delegate { SetState("idle", ""); })); if (Agent.CanRetry) r.Children.Add(Btn("Try again", Red, White, delegate { Agent.Retry(); })); body.Children.Add(r); }
    }
    void BuildType()
    {
        foreach (string[] l in history) { TextBlock x = Text("", 1); x.Inlines.Add(new Run(l[0] + "  ") { Foreground = Dim }); x.Inlines.Add(new Run(l[1])); body.Children.Add(x); }
        BuildBox(true);
    }
    void Item(string s, Action a) { Button b = Btn(s, Brushes.Transparent, Ink, a); b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(-12, 0, 0, 0); b.Padding = new Thickness(12, 6, 12, 7); body.Children.Add(b); }
    void BuildMenu()
    {
        Item("Talk  (" + Agent.TalkKey + ")", delegate { Show1(""); Agent.Talk(); });
        Item("Type a request", OpenType);
        Item(Cfg.On("mute", false) ? "Turn the voice on" : "Turn the voice off", delegate { Cfg.Set("mute", Cfg.On("mute", false) ? "0" : "1"); Speaker.Silence(); Refresh(); });
        string u = Undo.Describe(); if (u != null) Item("Undo: " + System.Text.RegularExpressions.Regex.Replace(u, @"[A-Za-z]:\\(?:[^\\]+\\)*", "").Replace("Move the new file ", "Remove "), delegate { Show1(""); Agent.UndoLast(); });
        if (!Cfg.Deck) Item("Settings", delegate { Show1(""); Agent.ShowSettings(); });
        Item("Show the action log", delegate { Show1(""); Agent.ShowLog(); });
        Item("Open my projects", delegate { Show1(""); Agent.ShowProjects(); });
        Item("Stop everything  (" + Agent.StopKey + ")", delegate { Show1(""); Stop.Halt(); });
        Item("Quit the agent", delegate { Agent.Quit(); });
    }

    // ---- motion and placement ----
    void Frame(object s, EventArgs e)
    {
        TimeSpan now = ((RenderingEventArgs)e).RenderingTime; if (now == last) return;
        double dt = Math.Min(.03, (now - last).TotalSeconds); last = now;
        if (moving)
        {
            if (calm) { w = tw; h = th; vw = vh = 0; }
            else
            {
                vw += ((tw - w) * 420 - vw * 36) * dt; w += vw * dt; vh += ((th - h) * 420 - vh * 36) * dt; h += vh * dt;
                if (Math.Abs(tw - w) + Math.Abs(th - h) < .3 && Math.Abs(vw) + Math.Abs(vh) < 4) { w = tw; h = th; vw = vh = 0; }
            }
            shell.Width = Math.Max(46, w); shell.Height = Math.Max(46, h); if (w == tw && h == th) moving = false;
        }
        icon.Step(now.TotalSeconds, dt, calm);
    }
    void Watch()
    {
        if (hwnd == IntPtr.Zero) return;
        POINT p; if (!GetCursorPos(out p)) return;
        if (mainOnly) p = new POINT(); IntPtr m = MonitorFromPoint(p, mainOnly ? 1u : 2u); if (mainOnly) GetCursorPos(out p);
        if (m != wantMonitor) { wantMonitor = m; wantSince = DateTime.UtcNow; }
        if (m != monitor && (monitor == IntPtr.Zero || (DateTime.UtcNow - wantSince).TotalMilliseconds > 350 && View != "type" && ask == null)) { monitor = m; Place(); }
        if (DateTime.UtcNow.Second != tick) { tick = DateTime.UtcNow.Second; Place(); }
        RECT r; GetWindowRect(hwnd, out r); double k = VisualTreeHelper.GetDpi(this).DpiScaleX, half = w * size * k / 2, cx = side == "left" ? r.l + 16 * k + half : side == "right" ? r.r - 16 * k - half : (r.l + r.r) / 2.0;
        bool on = p.y >= r.t + 10 * k && p.y <= r.t + (10 + h * size) * k && Math.Abs(p.x - cx) <= half;
        if (on == through && View != "type") { through = !on; int x = GetWindowLong(hwnd, -20); SetWindowLong(hwnd, -20, on ? x & ~0x20 : x | 0x20); if (!on && hover) Left1(); }
    }
    int tick = -1;
    void Place()
    {
        MI i = new MI(); i.size = Marshal.SizeOf(typeof(MI)); if (!GetMonitorInfo(monitor, ref i)) { monitor = IntPtr.Zero; return; }
        RECT r; GetWindowRect(hwnd, out r); int ww = r.r - r.l;
#if TEST
        SetWindowPos(hwnd, new IntPtr(-1), -9000, 0, 0, 0, 0x1 | 0x10 | 0x200);
#else
        SetWindowPos(hwnd, new IntPtr(-1), side == "left" ? i.mon.l : side == "right" ? i.mon.r - ww : i.mon.l + (i.mon.r - i.mon.l - ww) / 2, i.mon.t, 0, 0, 0x1 | 0x10 | 0x200);
#endif
    }
    public void Hide1(bool on) { SetWindowDisplayAffinity(hwnd, on ? 0x11u : 0u); }
#if TEST
    public string Info() { return State + "|" + title.Text + "|" + View + "|ask=" + (ask == null ? "" : ask.Title) + "|" + Math.Round(w) + "x" + Math.Round(h) + "/" + Math.Round(tw) + "x" + Math.Round(th) + "|speech=" + speech + "|" + said + "|end=" + endBody; }
    public void ForceHover(bool b) { hover = b; Refresh(); }
    public void ForcePeek(string v) { dropping = v == "drop"; if (v == "type") { View = "type"; more = false; } else if (v == "more") { View = "type"; more = true; } else if (v == "out") { View = "peek"; hover = false; Left1(); return; } else if (v == "try") { Peek(); return; } else View = v == "close" ? "" : "peek"; Refresh(); }
    public void ForceText(string t, bool send) { draft = t; Refresh(); if (send) SendDraft(); }
    public void ForceMenu() { Show1("menu"); }
    public byte[] Shot()
    {
        System.Windows.Media.Imaging.RenderTargetBitmap b = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(500 * size), (int)(640 * size), 96, 96, PixelFormats.Pbgra32); b.Render((Visual)Content);
        System.Windows.Media.Imaging.PngBitmapEncoder e = new System.Windows.Media.Imaging.PngBitmapEncoder(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b)); System.IO.MemoryStream m = new System.IO.MemoryStream(); e.Save(m); return m.ToArray();
    }
#endif
}

// The one continuous line that is the agent's face.
class ThreadIcon : FrameworkElement
{
    const int N = 72; readonly Point[] at = new Point[N]; public string State = "idle"; public Brush Color = Brushes.Black; double level, still; string lastState = "";
    static double S(double a) { return Math.Sin(a); }
    Point Aim(double u, double t)
    {
        double a = u * Math.PI * 2;
        switch (State)
        {
            case "listening": return new Point((u - .5) * 1.7, S(u * Math.PI) * (.1 + .9 * level) * S(u * 19 + t * 9));
            case "speaking": return new Point((u - .5) * 1.7, S(u * Math.PI) * (.15 + .75 * level) * S(u * 11 - t * 7));
            case "thinking": return new Point(.72 * S(3 * a + t * 1.6), .72 * S(2 * a + t));
            case "working": { double r = .68 + .07 * S(6 * a); return new Point(Math.Cos(a * .8 + t * 3) * r, S(a * .8 + t * 3) * r); }
            case "approval": { double q = Math.Min(3.9999, u * 4); int i = (int)q; double f = q - i, g = .92 + .08 * S(t * 4); double[] x = { -.55, .55, .55, -.55, -.55 }, y = { -.6, -.6, .6, .6, -.6 }; return new Point((x[i] + (x[i + 1] - x[i]) * f) * g, (y[i] + (y[i + 1] - y[i]) * f) * g); }
            case "done": return u < .35 ? new Point(-.65 + u / .35 * .45, .02 + u / .35 * .45) : new Point(-.2 + (u - .35) / .65 * .88, .47 - (u - .35) / .65 * .98);
            case "error": { double q = Math.Min(2.9999, u * 3); int i = (int)q; double f = q - i; double[] x = { -.7, -.15, .15, .7 }, y = { .35, -.45, .45, -.35 }; return new Point(x[i] + (x[i + 1] - x[i]) * f, y[i] + (y[i + 1] - y[i]) * f); }
            default: return new Point(.72 * S(a), .34 * S(2 * a));
        }
    }
    public void Wake() { lastState = ""; }
    public void Step(double t, double dt, bool calm)
    {
        if (State != lastState) { lastState = State; still = 0; }
        still += dt; bool rests = calm || State == "idle" || State == "done" || State == "error";
        if (rests && still > 1.2) return; // nothing moves, so nothing is drawn
        double lv = State == "listening" ? Mic.Level : Speaker.Level; level += (lv - level) * Math.Min(1, dt * 18);
        double k = calm ? 1 : 1 - Math.Exp(-dt * 9);
        for (int i = 0; i < N; i++) { Point p = Aim(i / (double)(N - 1), calm ? 0 : t); at[i] = new Point(at[i].X + (p.X - at[i].X) * k, at[i].Y + (p.Y - at[i].Y) * k); }
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext d)
    {
        double c = ActualWidth / 2, s = c * .96; StreamGeometry g = new StreamGeometry();
        using (StreamGeometryContext x = g.Open()) { x.BeginFigure(new Point(c + at[0].X * s, c + at[0].Y * s), false, false); for (int i = 1; i < N; i++) x.LineTo(new Point(c + at[i].X * s, c + at[i].Y * s), true, true); }
        Pen p = new Pen(Color, 2.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight)); d.DrawGeometry(null, p, g);
    }
}
