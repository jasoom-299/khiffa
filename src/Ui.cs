using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;


namespace Khiffa
{
    public static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int MessageBox(IntPtr h, string t, string c, uint f);
        public static string Dir { get { return System.IO.Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location); } }
        // a failed start must never be silent: say what happened and leave a note next to the program
        static void Fatal(object x)
        {
            if (Smoke.Folder != null) { File.WriteAllText(System.IO.Path.Combine(Smoke.Folder, "error.txt"), x + ""); Environment.Exit(1); }
            // a broken release must not lock people out: if a newer one is up, take it and start again
            try { var r = Updater.Check(); if (r != null) { Updater.Install(r); Updater.Restart(); Environment.Exit(0); } } catch { }
            try { File.WriteAllText(System.IO.Path.Combine(Dir, "Khiffa-error.txt"), DateTime.Now + "\r\nKhiffa " + Updater.Current + "  " + Environment.OSVersion + "  CLR " + Environment.Version + "\r\n" + x); } catch { }
            MessageBox(IntPtr.Zero, "البرنامج ما قدر يفتح. السبب محفوظ بملف Khiffa-error.txt جنب البرنامج.\n\n" + x, "Khiffa", 0x180010);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--smoke") { Directory.CreateDirectory(args[1]); Smoke.Folder = System.IO.Path.GetFullPath(args[1]); }
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Fatal(e.ExceptionObject);
            try { return Start(args.Contains("--updated")); } catch (Exception x) { Fatal(x); return 1; }
        }
        static int Start(bool updated)
        {
            bool first; using (var m = new System.Threading.Mutex(true, "Khiffa.Single", out first))
            {
                // after an update the old copy may still be closing
                if (!first && updated) try { first = m.WaitOne(15000); } catch (System.Threading.AbandonedMutexException) { first = true; }
                if (!first) return 0;
                System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Threading.Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
                var app = new Application();
                app.DispatcherUnhandledException += (s, e) =>
                {
                    if (Smoke.Folder != null) { e.Handled = true; Smoke.Error = e.Exception; return; }
                    var w = app.MainWindow as MainWindow; if (w == null || !w.IsLoaded) return; e.Handled = true; w.Toast("صار خطأ: " + e.Exception.Message);
                };
                using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Styles.xaml")) app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(s));
                Theme.Set(Theme.Saved());
                var win = new MainWindow();
                bool shown = false; win.ContentRendered += (s, e) => { if (shown) return; shown = true; if (Smoke.Folder != null) Smoke.Walk(win); else win.Update(updated, false); };
                return app.Run(win);
            }
        }
    }

    static class Theme
    {
        public static bool Light;
        public static bool Saved() { var v = Reg.Get("HKLM", @"SOFTWARE\Khiffa", "Light"); return v is int && (int)v == 1; }
        public static void Set(bool light)
        {
            Light = light; var r = Application.Current.Resources;
            var c = light ? new[] { "#E8EDF1", "#F8FAFB", "#D5DEE5", "#C3CED7", "#16202B", "#4D6070" } : new[] { "#16202B", "#1D2A37", "#2A3A49", "#33475A", "#EDF2F5", "#A2B4C2" };
            var n = new[] { "Bg", "Panel", "Raised", "Line", "Text", "Muted" };
            for (int i = 0; i < n.Length; i++) r[n[i]] = Br(c[i]);
        }
        public static SolidColorBrush Br(string h) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(h)); b.Freeze(); return b; }
        public static readonly Dictionary<Goal, SolidColorBrush> Goals = new Dictionary<Goal, SolidColorBrush> { { Goal.Fps, Br("#F0B429") }, { Goal.Light, Br("#7CC4E4") }, { Goal.Input, Br("#F0785A") }, { Goal.Net, Br("#63C08D") }, { Goal.Privacy, Br("#B3A4E8") } };
        public static readonly Dictionary<Goal, string> Names = new Dictionary<Goal, string> { { Goal.Fps, "FPS" }, { Goal.Light, "خفّة" }, { Goal.Input, "استجابة" }, { Goal.Net, "نت" }, { Goal.Privacy, "خصوصية" } };
        public static readonly Dictionary<Goal, string> Subs = new Dictionary<Goal, string> { { Goal.Fps, "فريمات أعلى وتقطيع أقل" }, { Goal.Light, "ويندوز سريع وخفيف باليد" }, { Goal.Input, "تأخير أقل بالماوس والكيبورد" }, { Goal.Net, "نتك لك ولألعابك" }, { Goal.Privacy, "بدون إعلانات وتتبع" } };
    }

    public class MainWindow : Window
    {
        readonly ContentControl body = new ContentControl { Focusable = false }; readonly Grid root = new Grid(); readonly StackPanel nav = new StackPanel { Margin = new Thickness(14, 22, 14, 14) };
        readonly HashSet<Goal> goals = new HashSet<Goal>(); readonly Dictionary<string, bool> picks = new Dictionary<string, bool>(); readonly Dictionary<string, RadioButton> navs = new Dictionary<string, RadioButton>();
        bool busy, touched; Border toast; DispatcherTimer toastTimer; List<Check> health; string page = "home";
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int s);

        public MainWindow()
        {
            Title = "Khiffa خفّة"; Width = Math.Min(1140, SystemParameters.WorkArea.Width); Height = Math.Min(780, SystemParameters.WorkArea.Height); MinWidth = 960; MinHeight = 560; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FlowDirection = FlowDirection.RightToLeft; UseLayoutRounding = true;
            FontFamily = new FontFamily(new Uri("pack://application:,,,/"), "./fonts/#IBM Plex Sans Arabic, Segoe UI"); FontSize = 14;
            SetResourceReference(BackgroundProperty, "Bg"); SetResourceReference(ForegroundProperty, "Text");
            try { using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.png")) Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); } catch { }
            SourceInitialized += (s, e) => TitleBar();

            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(218) }); root.ColumnDefinitions.Add(new ColumnDefinition());
            var side = new Border { Child = new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false } }; side.SetResourceReference(Border.BackgroundProperty, "Panel"); root.Children.Add(side);
            Grid.SetColumn(body, 1); root.Children.Add(body); Content = root;
            BuildNav(); Go("home"); PreviewMouseDown += (s, e) => touched = true; PreviewKeyDown += (s, e) => touched = true;
        }
        void TitleBar() { try { int v = Theme.Light ? 0 : 1; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref v, 4); } catch { } }

        // ---------- small builders ----------
        static TextBlock T(string s, double size = 14, FontWeight? w = null, string color = null, Thickness? m = null)
        {
            var t = new TextBlock { Text = s, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = m ?? new Thickness(0) }; if (w != null) t.FontWeight = w.Value;
            if (color != null) t.SetResourceReference(TextBlock.ForegroundProperty, color); return t;
        }
        static Button B(string s, string style, RoutedEventHandler h) { var b = new Button { Content = s }; b.SetResourceReference(StyleProperty, style); if (h != null) b.Click += h; return b; }
        static CheckBox C(string style, Brush br, bool on) { var c = new CheckBox { IsChecked = on, BorderBrush = br }; c.SetResourceReference(StyleProperty, style); return c; }
        static readonly FontWeight Semi = FontWeights.SemiBold, Bold = FontWeights.Bold;
        static Border Line(UIElement child, Thickness? pad = null) { var b = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = pad ?? new Thickness(0, 15, 0, 15), Child = child }; b.SetResourceReference(Border.BorderBrushProperty, "Line"); return b; }
        static ScrollViewer Page(FrameworkElement c) { c.Margin = new Thickness(38, 30, 38, 90); return new ScrollViewer { Content = c, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }; }
        static StackPanel Head(string title, string sub) { var p = new StackPanel { Margin = new Thickness(0, 0, 0, 14) }; p.Children.Add(T(title, 30, Bold)); if (sub != null) p.Children.Add(T(sub, 15, null, "Muted", new Thickness(0, 2, 0, 0))); return p; }
        static DockPanel Row(UIElement left, UIElement main) { var d = new DockPanel(); DockPanel.SetDock(left, Dock.Right); d.Children.Add(left); d.Children.Add(main); return d; }
        static Brush Sky { get { return Theme.Goals[Goal.Light]; } }

        // ---------- navigation ----------
        void BuildNav()
        {
            nav.Children.Clear(); navs.Clear();
            nav.Children.Add(T("خفّة", 32, Bold, null, new Thickness(12, 0, 0, 14)));
            Nav("home", "وش تبي من جهازك؟", null); Nav("health", "فحص الجهاز", null); Gap("كل التويكات");
            foreach (Goal g in Enum.GetValues(typeof(Goal))) Nav("goal" + (int)g, Theme.Names[g], Theme.Goals[g]);
            Gap("أدوات"); Nav("play", "قبل اللعب", null); Nav("startup", "برامج الإقلاع", null); Nav("clean", "تنظيف", null);
            Gap("أمان"); Nav("undo", "التراجع", null); Nav("myths", "تويكات ما تنفع", null);
            var th = B(Theme.Light ? "الوضع الغامق" : "الوضع الفاتح", "Link", (s, e) => { Theme.Set(!Theme.Light); try { using (var k = Reg.Create("HKLM", @"SOFTWARE\Khiffa")) k.SetValue("Light", Theme.Light ? 1 : 0); } catch { } TitleBar(); BuildNav(); Mark(); });
            th.HorizontalAlignment = HorizontalAlignment.Left; th.Margin = new Thickness(12, 18, 0, 0); nav.Children.Add(th);
            var up = B("نسخة " + Fmt.Ltr(Updater.Current) + "، تحقق من التحديثات", "Link", (s, e) => Update(false, true)); up.HorizontalAlignment = HorizontalAlignment.Left; up.Margin = new Thickness(12, 6, 0, 0); nav.Children.Add(up);
        }
        void Gap(string s) { nav.Children.Add(T(s, 12.5, null, "Muted", new Thickness(12, 15, 0, 3))); }
        void Nav(string id, string text, Brush dot)
        {
            var r = new RadioButton { Content = text, GroupName = "nav", BorderBrush = dot }; r.SetResourceReference(StyleProperty, "Nav");
            r.Click += (s, e) => Go(id); navs[id] = r; nav.Children.Add(r);
        }
        void Mark() { RadioButton r; if (navs.TryGetValue(page, out r)) r.IsChecked = true; }
        public void Go(string id)
        {
            page = id; Mark();
            if (id == "home") Home(); else if (id == "health") HealthPage(); else if (id.StartsWith("goal")) GoalPage((Goal)int.Parse(id.Substring(4)));
            else if (id == "play") PlayPage(); else if (id == "startup") StartupPage(); else if (id == "clean") CleanPage(); else if (id == "undo") UndoPage(); else MythsPage();
        }

        // ---------- home: choose a goal, get a plan ----------
        static IEnumerable<Tweak> For(Goal g) { return Catalog.All.Where(t => t.Goal == g && t.Visible); }
        void Home()
        {
            var p = new StackPanel(); p.Children.Add(Head("وش تبي من جهازك؟", "اختار واحد أو أكثر، ونجهز لك التويكات اللي تناسبه."));
            var tiles = new UniformGrid { Rows = 1, Margin = new Thickness(-5, 16, -5, 0) }; var plan = new StackPanel { Margin = new Thickness(0, 22, 0, 0) };
            foreach (Goal g in Enum.GetValues(typeof(Goal)))
            {
                var goal = g; var txt = new StackPanel(); txt.Children.Add(new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = Theme.Names[g], FontSize = 31, FontWeight = Bold } });
                txt.Children.Add(new TextBlock { Text = Theme.Subs[g], FontSize = 13.5, TextWrapping = TextWrapping.Wrap, Opacity = 0.85, Height = 42 });
                var b = new ToggleButton { Content = txt, Height = 186, Margin = new Thickness(5, 0, 5, 0), BorderBrush = Theme.Goals[g], IsChecked = goals.Contains(g) }; b.SetResourceReference(StyleProperty, "Goal");
                System.Windows.Automation.AutomationProperties.SetName(b, Theme.Names[g]);
                b.Click += (s, e) => { if (b.IsChecked == true) goals.Add(goal); else goals.Remove(goal); Plan(plan); }; tiles.Children.Add(b);
            }
            if (PointDate == null) p.Children.Add(PointRow()); p.Children.Add(tiles); p.Children.Add(plan); Plan(plan); body.Content = Page(p);
        }
        void Plan(StackPanel p)
        {
            p.Children.Clear();
            if (goals.Count == 0)
            {
                var gp = Sys.Gpus.Count > 0 ? string.Join("، ", Sys.Gpus.Select(x => Fmt.Ltr(x))) : "غير معروف"; var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
                string[][] rows = { new[] { "المعالج", Fmt.Ltr(Sys.Cpu) }, new[] { "كرت الشاشة", gp }, new[] { "الرام", Fmt.Ltr(Math.Round(Memory.Total / 1073741824.0) + " GB") }, new[] { "ويندوز", Fmt.Ltr((Sys.Win11 ? "11" : "10") + " (" + Sys.Build + ")") } };
                for (int i = 0; i < rows.Length; i++)
                {
                    g.RowDefinitions.Add(new RowDefinition()); var a = T(rows[i][0], 14, null, "Muted", new Thickness(0, 4, 28, 4)); var b = T(rows[i][1], 14, FontWeights.Medium, null, new Thickness(0, 4, 0, 4));
                    Grid.SetRow(a, i); Grid.SetRow(b, i); Grid.SetColumn(b, 1); g.Children.Add(a); g.Children.Add(b);
                }
                p.Children.Add(T("جهازك", 18, Semi, null, new Thickness(0, 10, 0, 6))); p.Children.Add(g);
                var h = B("افحص الجهاز أول", "Btn", (s, e) => Go("health")); h.HorizontalAlignment = HorizontalAlignment.Left; h.Margin = new Thickness(0, 14, 0, 0); p.Children.Add(h); return;
            }
            var list = goals.OrderBy(x => x).SelectMany(For).Where(t => !t.IsApplied).ToList();
            int done = goals.SelectMany(For).Count() - list.Count;
            if (list.Count == 0) { p.Children.Add(T("كل تويكات هالاختيار شغالة عندك.", 18, Semi, null, new Thickness(0, 10, 0, 4))); p.Children.Add(T("تقدر تغير أي وحدة من قائمة «كل التويكات».", 14, null, "Muted")); return; }
            var go = B("", "Primary", null); Action count = () => { int n = list.Count(Pick); go.Content = n == 0 ? "ما اخترت شي" : "طبّق " + Num(n); go.IsEnabled = n > 0; };
            var bar = new StackPanel { Orientation = Orientation.Horizontal }; bar.Children.Add(go); p.Children.Add(bar);
            p.Children.Add(T("المؤشر عليها هي اللي ننصح فيها لجهازك." + (done > 0 ? " وعندك " + Num(done) + " شغالة من قبل." : ""), 13.5, null, "Muted", new Thickness(0, 10, 0, 4)));
            foreach (var t in list)
            {
                var tw = t; var c = C("Tick", Theme.Goals[t.Goal], Pick(t)); c.Click += (s, e) => { picks[tw.Id] = c.IsChecked == true; count(); }; c.VerticalAlignment = VerticalAlignment.Top; c.Margin = new Thickness(0, 2, 6, 0);
                System.Windows.Automation.AutomationProperties.SetName(c, t.Title);
                var d = new DockPanel(); DockPanel.SetDock(c, Dock.Left); d.Children.Add(c); d.Children.Add(Info(t)); p.Children.Add(Line(d, new Thickness(0, 12, 0, 12)));
            }
            count(); go.Click += async (s, e) => await ApplyMany(list.Where(Pick).ToList());
        }
        bool Pick(Tweak t) { bool v; return picks.TryGetValue(t.Id, out v) ? v : t.Rec(); }
        static string Num(int n) { return n == 1 ? "تويك واحد" : n == 2 ? "تويكين" : n <= 10 ? n + " تويكات" : n + " تويك"; }

        async Task ApplyMany(List<Tweak> l)
        {
            if (busy) return; busy = true;
            try
            {
                if (!await FirstTime()) return;
                var w = Overlay("نطبق " + Num(l.Count), null); var bad = new List<string>();
                try { await Task.Run(() => { foreach (var t in l) try { t.Apply(); } catch (Exception x) { bad.Add(t.Title + ": " + x.Message); } }); } finally { root.Children.Remove(w); }
                int okc = l.Count - bad.Count; var need = l.Where(t => t.IsApplied).Select(t => t.Need).DefaultIfEmpty(Need.None).Max();
                string msg = need == Need.Restart ? "أعد تشغيل الجهاز عشان تشتغل كلها." : need == Need.Explorer ? "باقي نعيد تشغيل واجهة ويندوز. شريط المهام بيختفي ثانيتين ويرجع." : "كلها اشتغلت على طول.";
                if (bad.Count > 0) msg += "\n\nما تطبق:\n" + string.Join("\n", bad);
                string title = okc == 0 ? "ما تطبق شي" : "طبقنا " + Num(okc);
                if (need == Need.Restart) { if (await Ask(title, msg, "أعد التشغيل الحين", "بعدين")) Sys.Run("shutdown.exe", "/r /t 5"); }
                else if (need == Need.Explorer) { if (await Ask(title, msg, "أعد تشغيل الواجهة", "بعدين")) await Task.Run(() => RestartExplorer()); }
                else await Ask(title, msg, "تمام", null);
            }
            finally { busy = false; if (page == "home") Home(); }
        }
        // ---------- restore point: offered once, before the very first tweak ----------
        const string App = @"SOFTWARE\Khiffa";
        static string PointDate { get { return Reg.Get("HKLM", App, "RestorePoint") as string; } }
        static bool Asked { get { return PointDate != null || Reg.Get("HKLM", App, "RestoreAsked") != null; } }
        static void Remember(string name, object v) { using (var k = Reg.Create("HKLM", App)) k.SetValue(name, v); }
        public Task<int> AskRestorePoint()
        {
            return Choose("نحفظ نقطة استعادة أول؟", "هذا أول تويك لك. نقطة الاستعادة ترجع ويندوز كامل لو صار شي ما توقعته. نسألك مرة وحدة بس، وبعدها طبق اللي تبي.", "احفظها وكمّل", "كمّل بدونها", "إلغاء");
        }
        // false = the person changed their mind, apply nothing
        async Task<bool> FirstTime()
        {
            if (Asked) return true;
            int c = await AskRestorePoint(); if (c != 0 && c != 1) return false;
            if (c == 0 && !await MakePoint() && !await Ask("نكمل بدون نقطة استعادة؟", "القيم الأصلية لكل تويك ننسخها على أي حال، وتقدر ترجعها من صفحة التراجع.", "كمّل", "إلغاء")) return false;
            Remember("RestoreAsked", 1); return true;
        }
        async Task<bool> MakePoint()
        {
            var o = Overlay("نحفظ نقطة استعادة", "ممكن تاخذ دقيقة."); bool ok; try { ok = await Task.Run(() => RestorePoint.Create()); } finally { root.Children.Remove(o); }
            if (!ok && await Ask("ما قدرنا نحفظ النقطة", "على الأغلب «حماية النظام» مطفية على قرص ويندوز. تبي نشغلها ونحاول مرة ثانية؟ تاخذ شوي من مساحة القرص.", "شغلها واحفظ", "لا"))
            { o = Overlay("نشغل الحماية ونحفظ النقطة", "ممكن تاخذ دقيقة."); try { ok = await Task.Run(() => RestorePoint.Enable() && RestorePoint.Create()); } finally { root.Children.Remove(o); } if (!ok) Toast("ويندوز ما سمح نحفظ نقطة استعادة."); }
            if (ok) { Remember("RestorePoint", DateTime.Now.ToString("yyyy-MM-dd HH:mm")); Toast("حفظنا نقطة الاستعادة. اسمها Khiffa."); }
            return ok;
        }
        UIElement PointRow()
        {
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 20, 0) }; string d = PointDate;
            t.Children.Add(T(d == null ? "قبل أي شي: احفظ نقطة استعادة" : "نقطة الاستعادة محفوظة", 15.5, Semi)); t.Children.Add(T(d == null ? "مرة وحدة تكفي. ترجع ويندوز كامل لو صار شي ما توقعته." : Fmt.Ltr(d), 13.5, null, "Muted"));
            var b = B(d == null ? "احفظها الحين" : "سوّ وحدة جديدة", "Btn", async (s, e) => { if (busy) return; busy = true; try { await MakePoint(); } finally { busy = false; } Go(page); }); b.VerticalAlignment = VerticalAlignment.Center;
            var x = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 4, 0, 18), Child = Row(b, t) }; x.SetResourceReference(Border.BackgroundProperty, "Panel"); return x;
        }

        // ---------- updates ----------
        public async void Update(bool justUpdated, bool byHand)
        {
            Updater.CleanUp(); if (justUpdated) Toast("تحدث البرنامج للنسخة " + Fmt.Ltr(Updater.Current) + ".");
            try
            {
                var r = await Task.Run(() => Updater.Check()); if (r == null) { if (byHand) Toast("عندك آخر نسخة."); return; }
                await Task.Run(() => Updater.Install(r));
                // nothing started yet: switch over right away. Otherwise never interrupt.
                if (!touched && !busy) { Reopen(); return; }
                Toast("نزلت النسخة " + Fmt.Ltr(r.Version) + ". بتشتغل أول ما تفتح البرنامج مرة ثانية.", "أعد الفتح", Reopen);
            }
            catch (Exception x) { if (byHand) Toast("ما قدرنا نوصل لـ GitHub: " + x.Message); }
        }
        void Reopen() { if (busy) { Toast("ننتظر يخلص الشغل الحالي أول."); return; } Updater.Restart(); Application.Current.Shutdown(); }
        public void PickGoals(params Goal[] g) { foreach (var x in g) goals.Add(x); Go("home"); }

        static void RestartExplorer()
        {
            int ses = Process.GetCurrentProcess().SessionId; foreach (var p in Process.GetProcessesByName("explorer")) try { if (p.SessionId == ses) p.Kill(); } catch { }
            for (int i = 0; i < 12; i++) { System.Threading.Thread.Sleep(500); if (Process.GetProcessesByName("explorer").Any(p => p.SessionId == ses)) return; }
            Process.Start(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
        }

        // ---------- tweak rows ----------
        static StackPanel Info(Tweak t)
        {
            var p = new StackPanel { Margin = new Thickness(0, 0, 20, 0) }; var h = new WrapPanel(); h.Children.Add(T(t.Title, 16, Semi, null, new Thickness(0, 0, 10, 0)));
            var tech = T(t.Tech, 13, null, "Muted"); tech.VerticalAlignment = VerticalAlignment.Center; h.Children.Add(tech); p.Children.Add(h); p.Children.Add(T(t.Desc, 14, null, "Muted", new Thickness(0, 2, 0, 0)));
            if (t.Note != null) p.Children.Add(T(t.Note, 13.5, null, null, new Thickness(0, 3, 0, 0)));
            var ef = t.Effect == Khiffa.Effect.Clear ? "أثره واضح" : t.Effect == Khiffa.Effect.Small ? "أثره بسيط" : "أثره يعتمد على جهازك"; if (t.Need == Need.Restart) ef += "، ويحتاج إعادة تشغيل";
            var foot = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 0) }; foot.Children.Add(T(ef, 13, FontWeights.Medium, null, new Thickness(0, 2, 18, 0)));
            var det = T(string.Join("\n", t.Ops().Select(o => o.Describe())), 12.5, null, "Muted"); det.FlowDirection = FlowDirection.LeftToRight; det.TextAlignment = TextAlignment.Left;
            var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed, Child = det }; box.SetResourceReference(Border.BackgroundProperty, "Panel");
            Button lk = null; lk = B("وش يتغير بالضبط", "Link", (s, e) => { bool open = box.Visibility == Visibility.Visible; box.Visibility = open ? Visibility.Collapsed : Visibility.Visible; lk.Content = open ? "وش يتغير بالضبط" : "إخفاء التفاصيل"; });
            foot.Children.Add(lk); p.Children.Add(foot); p.Children.Add(box); return p;
        }
        void GoalPage(Goal g)
        {
            var p = new StackPanel(); p.Children.Add(Head(Theme.Names[g], Theme.Subs[g]));
            foreach (var t in For(g))
            {
                var tw = t; var sw = C("Switch", Theme.Goals[g], t.IsApplied); sw.VerticalAlignment = VerticalAlignment.Top; sw.Margin = new Thickness(0, 2, 0, 0); System.Windows.Automation.AutomationProperties.SetName(sw, t.Title);
                sw.Click += async (s, e) =>
                {
                    bool on = sw.IsChecked == true; if (busy) { sw.IsChecked = !on; return; } sw.IsEnabled = false; busy = true;
                    try { if (on && !await FirstTime()) return; await Task.Run(() => { if (on) tw.Apply(); else tw.Revert(); }); After(tw, on); } catch (Exception x) { Toast("ما ضبطت: " + x.Message); }
                    finally { busy = false; sw.IsChecked = tw.IsApplied; sw.IsEnabled = true; }
                };
                p.Children.Add(Line(Row(sw, Info(t))));
            }
            if (g == Goal.Net) p.Children.Add(DnsBox());
            body.Content = Page(p);
        }
        void After(Tweak t, bool on)
        {
            string d = on ? "شغلنا «" + t.Title + "»." : "رجعنا «" + t.Title + "» مثل ما كان.";
            if (t.Need == Need.Explorer) Toast(d + " تكمل بعد إعادة تشغيل الواجهة.", "أعد تشغيل الواجهة", () => Task.Run(() => RestartExplorer()));
            else if (t.Need == Need.Restart) Toast(d + " تكمل بعد إعادة تشغيل الجهاز."); else Toast(d);
        }

        // ---------- DNS ----------
        UIElement DnsBox()
        {
            var p = new StackPanel { Margin = new Thickness(0, 24, 0, 0) }; p.Children.Add(T("أسرع DNS لنتك", 20, Semi)); p.Children.Add(T("يسرّع فتح المواقع والمتاجر. البنق داخل اللعبة يعتمد على السيرفر ومزود الخدمة، والـ DNS ما يغيره.", 14, null, "Muted", new Thickness(0, 2, 0, 10)));
            var list = new StackPanel(); Action draw = null; var known = Dns2.Known(); double now = -1;
            draw = () =>
            {
                list.Children.Clear(); var cur = Dns2.Current(); string ms = now >= 0 ? "  " + Fmt.Ltr(now.ToString("0") + " ms") : "";
                list.Children.Add(Line(T("الحين: " + (cur.Count == 0 ? "ما فيه شبكة متصلة" : string.Join("، ", cur)) + ms, 14.5, FontWeights.Medium), new Thickness(0, 10, 0, 10)));
                foreach (var d in known.OrderBy(x => x.Ms < 0 ? 9999 : x.Ms))
                {
                    var s = d; bool used = cur.Contains(d.A); var b = B(used ? "مستخدم" : "استخدمه", "Btn", async (o, e) => { ((Button)o).IsEnabled = false; try { await Task.Run(() => Dns2.Set(s)); Toast("غيرنا الـ DNS إلى " + s.Name + ". ترجعه من صفحة التراجع."); } catch (Exception x) { Toast("ما تغير: " + x.Message); } await Task.Delay(700); draw(); }); b.IsEnabled = !used;
                    var h = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; h.Children.Add(T(d.Name, 15, Semi, null, new Thickness(0, 0, 14, 0))); h.Children.Add(T(d.A, 14, null, "Muted", new Thickness(0, 0, 14, 0))); if (d.Ms >= 0) h.Children.Add(T(Fmt.Ltr(d.Ms.ToString("0") + " ms"), 15, Semi)); else if (d.Ms == -2) h.Children.Add(T("ما رد", 14, null, "Muted"));
                    list.Children.Add(Line(Row(b, h), new Thickness(0, 8, 0, 8)));
                }
            };
            var test = B("قِس السرعة", "Primary", async (o, e) => { var b = (Button)o; b.IsEnabled = false; b.Content = "نقيس…"; await Task.Run(() => { var c = Dns2.Current().FirstOrDefault(); if (c != null) try { now = Dns2.Measure(c); } catch { } foreach (var d in known) { double m = -1; try { m = Dns2.Measure(d.A); } catch { } d.Ms = m < 0 ? -2 : m; } }); draw(); b.Content = "قِس مرة ثانية"; b.IsEnabled = true; });
            test.HorizontalAlignment = HorizontalAlignment.Left; test.Margin = new Thickness(0, 0, 0, 8); p.Children.Add(test); p.Children.Add(list); draw(); return p;
        }

        // ---------- health ----------
        async void HealthPage()
        {
            var p = new StackPanel(); p.Children.Add(Head("فحص الجهاز", "أشياء تفرق أكثر من أي تويك، وكثير ناس ناسينها.")); var l = new StackPanel(); p.Children.Add(l); body.Content = Page(p);
            Action draw = () =>
            {
                l.Children.Clear();
                foreach (var c in health)
                {
                    var k = c; var t = new StackPanel { Margin = new Thickness(0, 0, 20, 0) }; t.Children.Add(T(c.Title, 16, Semi)); t.Children.Add(T(c.Text, 14, null, "Muted", new Thickness(0, 2, 0, 0)));
                    var bar = new Border { Width = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 2, 16, 2), Background = c.State == 1 ? Theme.Goals[Goal.Input] : c.State == 0 ? Theme.Goals[Goal.Net] : Sky }; var inner = new DockPanel(); DockPanel.SetDock(bar, Dock.Left); inner.Children.Add(bar); inner.Children.Add(t);
                    UIElement row = inner; if (c.Button != null) { var b = B(c.Button, "Btn", (s, e) => { try { Process.Start(new ProcessStartInfo(k.Link) { UseShellExecute = true }); } catch { Toast("ما قدرنا نفتح الإعداد. افتحه من إعدادات ويندوز."); } }); b.VerticalAlignment = VerticalAlignment.Center; row = Row(b, inner); }
                    l.Children.Add(Line(row));
                }
                var again = B("افحص مرة ثانية", "Btn", (s, e) => { health = null; Go("health"); }); again.HorizontalAlignment = HorizontalAlignment.Left; again.Margin = new Thickness(0, 18, 0, 0); l.Children.Add(again);
            };
            if (health == null) { l.Children.Add(T("نفحص…", 15, null, "Muted")); health = await Task.Run(() => Health.Run()); }
            draw();
        }

        // ---------- before play ----------
        void PlayPage()
        {
            var p = new StackPanel(); p.Children.Add(Head("قبل اللعب", "سكر اللي ما تحتاجه وفضي الرام قبل ما تفتح اللعبة."));
            var mem = T("", 15, FontWeights.Medium, null, new Thickness(0, 0, 0, 10)); Action m = () => { long sb = Memory.Standby; mem.Text = "الرام المستخدمة " + Fmt.Size(Memory.Used) + " من " + Fmt.Size(Memory.Total) + (sb > 0 ? "، والكاش " + Fmt.Size(sb) : ""); }; m(); p.Children.Add(mem);
            var sel = new List<AppUse>(); var list = new StackPanel(); var close = B("سكر المختار", "Primary", null); close.IsEnabled = false;
            var purge = B("فضي كاش الرام", "Btn", async (s, e) => { long a = Memory.Standby; bool ok = await Task.Run(() => Memory.PurgeStandby()); m(); long b = Memory.Standby; Toast(ok ? (a > 0 && b >= 0 && a > b ? "فضينا " + Fmt.Size(a - b) + " من الكاش." : "فضينا الكاش.") : "ويندوز ما سمح بتفريغ الكاش."); }); purge.Margin = new Thickness(10, 0, 0, 0);
            var bar = new StackPanel { Orientation = Orientation.Horizontal }; bar.Children.Add(close); bar.Children.Add(purge); p.Children.Add(bar);
            p.Children.Add(T("تفريغ الكاش يفيد إذا رامك 16 أو أقل واللعبة تقطع. غير كذا ويندوز يفضيه بنفسه.", 13.5, null, "Muted", new Thickness(0, 10, 0, 6))); p.Children.Add(list); body.Content = Page(p);
            Func<Task> load = async () =>
            {
                list.Children.Clear(); list.Children.Add(T("نشوف البرامج الشغالة…", 14, null, "Muted")); var apps = await Task.Run(() => Apps.List()); list.Children.Clear(); sel.Clear(); close.IsEnabled = false; m();
                if (apps.Count == 0) list.Children.Add(T("ما فيه برامج تاخذ رام تستاهل تسكرها.", 15, null, "Muted", new Thickness(0, 10, 0, 0)));
                foreach (var a in apps)
                {
                    var x = a; var c = C("Tick", Sky, false); c.Content = a.Name; c.Click += (s, e) => { if (c.IsChecked == true) sel.Add(x); else sel.Remove(x); close.IsEnabled = sel.Count > 0; };
                    list.Children.Add(Line(Row(T(Fmt.Size(a.Mem), 14.5, Semi), c), new Thickness(0, 10, 0, 10)));
                }
            };
            close.Click += async (s, e) =>
            {
                if (!await Ask("نسكر " + sel.Count + (sel.Count == 1 ? " برنامج؟" : " برامج؟"), string.Join("، ", sel.Select(x => x.Name)) + "\n\nاحفظ شغلك فيها أول.", "سكرها", "إلغاء")) return;
                var o = Overlay("نسكر البرامج", null); List<string> left; var pick = sel.ToList(); try { left = await Task.Run(() => Apps.Close(pick)); } finally { root.Children.Remove(o); }
                Toast(left.Count == 0 ? "سكرناها." : "هذي تنتظر ردك، يمكن فيها شي ما انحفظ: " + string.Join("، ", left)); if (page == "play") await load();
            };
            var _ = load();
        }

        // ---------- startup ----------
        void StartupPage()
        {
            var p = new StackPanel(); p.Children.Add(Head("برامج الإقلاع", "كل برنامج هنا يشتغل مع ويندوز وياخذ رام. طف اللي ما تحتاجه من أول ما تفتح الجهاز."));
            var l = Startup.List(); if (l.Count == 0) p.Children.Add(T("ما فيه برامج تشتغل مع ويندوز.", 15, null, "Muted"));
            foreach (var i in l)
            {
                var it = i; var sw = C("Switch", Sky, i.Enabled); System.Windows.Automation.AutomationProperties.SetName(sw, i.Name); sw.Click += (s, e) => { try { it.Set(sw.IsChecked == true); Toast((sw.IsChecked == true ? "بيشتغل " : "ما بيشتغل ") + it.Name + " مع ويندوز من الإقلاع الجاي."); } catch (Exception x) { Toast("ما تغير: " + x.Message); } sw.IsChecked = it.Enabled; };
                var t = new StackPanel { Margin = new Thickness(0, 0, 20, 0) }; t.Children.Add(T(i.Name, 15.5, Semi)); var c = T(i.Cmd, 12.5, null, "Muted"); c.TextWrapping = TextWrapping.NoWrap; c.TextTrimming = TextTrimming.CharacterEllipsis; c.FlowDirection = FlowDirection.LeftToRight; c.HorizontalAlignment = HorizontalAlignment.Left; t.Children.Add(c);
                p.Children.Add(Line(Row(sw, t), new Thickness(0, 11, 0, 11)));
            }
            body.Content = Page(p);
        }

        // ---------- cleaning ----------
        async void CleanPage()
        {
            var p = new StackPanel(); p.Children.Add(Head("تنظيف", "يفضي مساحة. ما يزيد الـ FPS إلا إذا قرصك قرب يمتلي.")); var items = CleanItem.All(); var go = B("نحسب الأحجام…", "Primary", null); go.IsEnabled = false; go.HorizontalAlignment = HorizontalAlignment.Left; p.Children.Add(go); var list = new StackPanel { Margin = new Thickness(0, 10, 0, 0) }; p.Children.Add(list); body.Content = Page(p);
            Action sum = () => { long n = items.Where(i => i.On).Sum(i => i.Size); go.Content = n > 0 ? "امسح " + Fmt.Size(n) : "ما فيه شي مختار ينمسح"; go.IsEnabled = n > 0; };
            Action draw = () => { list.Children.Clear(); foreach (var i in items) { var it = i; var c = C("Tick", Sky, i.On); c.VerticalAlignment = VerticalAlignment.Top; c.Margin = new Thickness(0, 2, 6, 0); System.Windows.Automation.AutomationProperties.SetName(c, i.Title); c.Click += (s, e) => { it.On = c.IsChecked == true; sum(); }; var t = new StackPanel { Margin = new Thickness(0, 0, 20, 0) }; t.Children.Add(T(i.Title, 16, Semi)); t.Children.Add(T(i.Text, 14, null, "Muted")); var d = new DockPanel(); DockPanel.SetDock(c, Dock.Left); d.Children.Add(c); d.Children.Add(t); list.Children.Add(Line(Row(T(Fmt.Size(i.Size), 15, Semi), d), new Thickness(0, 12, 0, 12))); } sum(); };
            await Task.Run(() => { foreach (var i in items) i.Measure(); }); draw();
            go.Click += async (s, e) =>
            {
                var pick = items.Where(i => i.On && i.Size > 0).ToList(); if (!await Ask("نمسح " + Fmt.Size(pick.Sum(i => i.Size)) + "؟", string.Join("، ", pick.Select(i => i.Title)) + "\n\nالمسح نهائي وما يرجع من صفحة التراجع.", "امسح", "إلغاء")) return;
                var o = Overlay("نمسح الملفات", "اللي مستخدمة الحين نتركها."); long n = 0; try { await Task.Run(() => { foreach (var i in pick) n += i.Clean(); foreach (var i in items) i.Measure(); }); } finally { root.Children.Remove(o); }
                draw(); Toast("مسحنا " + Fmt.Size(n) + ".");
            };
        }

        // ---------- undo ----------
        void UndoPage()
        {
            var ids = Backup.Ids(); var p = new StackPanel(); p.Children.Add(Head("التراجع", "كل شي غيرناه محفوظة قيمته الأصلية هنا.")); p.Children.Add(PointRow()); Func<string, string> name = id => { if (id == "dns") return "تغيير الـ DNS"; var t = Catalog.ById(id); return t == null ? id : t.Title; };
            Action<string> rev = id => { if (id == "dns") Dns2.Revert(); else Catalog.ById(id).Revert(); };
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var all = B("رجّع كل شي مثل ما كان", "Primary", async (s, e) =>
            {
                if (!await Ask("نرجع كل شي؟", "بنرجع القيم الأصلية لكل اللي بالقائمة.", "رجّع", "إلغاء")) return; var bad = new List<string>(); var o = Overlay("نرجع القيم الأصلية", null);
                try { await Task.Run(() => { foreach (var id in ids) try { rev(id); } catch (Exception x) { bad.Add(name(id) + ": " + x.Message); } }); } finally { root.Children.Remove(o); }
                Go("undo"); if (await Ask(bad.Count == 0 ? "رجع كل شي" : "رجع أغلبها", bad.Count == 0 ? "أعد تشغيل الجهاز عشان تكمل." : "ما رجع:\n" + string.Join("\n", bad), "أعد التشغيل الحين", "بعدين")) Sys.Run("shutdown.exe", "/r /t 5");
            }); all.IsEnabled = ids.Count > 0; bar.Children.Add(all);
            var sr = B("افتح استعادة النظام", "Btn", (s, e) => { try { Process.Start(System.IO.Path.Combine(Environment.SystemDirectory, "rstrui.exe")); } catch { Toast("استعادة النظام مو متوفرة على جهازك."); } }); sr.Margin = new Thickness(10, 0, 0, 0); bar.Children.Add(sr); p.Children.Add(bar);
            if (ids.Count == 0) p.Children.Add(T("ما غيرنا شي للحين. أول ما تطبق تويك بيطلع لك هنا.", 15, null, "Muted", new Thickness(0, 10, 0, 0)));
            foreach (var i in ids)
            {
                var id = i; var b = B("رجّعه", "Btn", async (s, e) => { ((Button)s).IsEnabled = false; try { await Task.Run(() => rev(id)); var t = Catalog.ById(id); if (t != null) After(t, false); else Toast("رجعنا الـ DNS مثل ما كان."); } catch (Exception x) { Toast("ما رجع: " + x.Message); } Go("undo"); });
                var h = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; h.Children.Add(T(name(i), 15.5, Semi)); h.Children.Add(T(Backup.When(i), 13, null, "Muted")); p.Children.Add(Line(Row(b, h), new Thickness(0, 10, 0, 10)));
            }
            body.Content = Page(p);
        }

        void MythsPage()
        {
            var p = new StackPanel(); p.Children.Add(Head("تويكات ما تنفع", "منتشرة بالبرامج واليوتيوب، وتركناها عمداً."));
            foreach (var m in Catalog.Myths) { var t = new StackPanel(); t.Children.Add(T(m[0], 16, Semi)); t.Children.Add(T(m[1], 14, null, "Muted", new Thickness(0, 2, 0, 0))); p.Children.Add(Line(t, new Thickness(0, 12, 0, 12))); }
            body.Content = Page(p);
        }

        // ---------- overlay, dialog, toast ----------
        Grid Shade(UIElement c)
        {
            var g = new Grid(); g.Children.Add(new Rectangle { Fill = Brushes.Black, Opacity = 0.55 }); var b = new Border { MaxWidth = 520, MinWidth = 380, CornerRadius = new CornerRadius(12), Padding = new Thickness(28, 24, 28, 24), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = c }; b.SetResourceReference(Border.BackgroundProperty, "Raised"); g.Children.Add(b);
            Grid.SetColumnSpan(g, 2); KeyboardNavigation.SetTabNavigation(g, KeyboardNavigationMode.Cycle); Panel.SetZIndex(g, 10); root.Children.Add(g); return g;
        }
        Grid Overlay(string title, string sub)
        {
            var p = new StackPanel(); p.Children.Add(T(title + "…", 18, Semi)); if (sub != null) p.Children.Add(T(sub, 14, null, "Muted")); var pb = new ProgressBar { IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 14, 0, 0), BorderThickness = new Thickness(0), Foreground = Sky, Background = Brushes.Transparent }; p.Children.Add(pb); return Shade(p);
        }
        public async Task<bool> Ask(string title, string text, string yes, string no) { return await (no == null ? Choose(title, text, yes) : Choose(title, text, yes, no)) == 0; }
        // index of the button pressed, or -1 for Escape. The last button takes the focus: it is always the harmless one.
        Task<int> Choose(string title, string text, params string[] buttons)
        {
            var tc = new TaskCompletionSource<int>(); var p = new StackPanel(); p.Children.Add(T(title, 20, Bold)); p.Children.Add(new ScrollViewer { MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, Content = T(text, 14.5, null, null, new Thickness(0, 8, 0, 20)) });
            Grid g = null; Action<int> end = r => { root.Children.Remove(g); tc.TrySetResult(r); }; var bar = new StackPanel { Orientation = Orientation.Horizontal }; Button last = null;
            for (int i = 0; i < buttons.Length; i++) { int n = i; last = B(buttons[i], i == 0 ? "Primary" : "Btn", (s, e) => end(n)); if (i > 0) { last.Margin = new Thickness(10, 0, 0, 0); last.SetResourceReference(BackgroundProperty, "Line"); } bar.Children.Add(last); }
            p.Children.Add(bar); g = Shade(p); g.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { e.Handled = true; end(-1); } }; Dispatcher.BeginInvoke(new Action(() => last.Focus()), DispatcherPriority.Input); return tc.Task;
        }
        public void Toast(string s, string act = null, Action a = null)
        {
            if (toast != null) root.Children.Remove(toast); if (toastTimer != null) toastTimer.Stop();
            var d = new DockPanel(); if (act != null) { var b = B(act, "Btn", (o, e) => { root.Children.Remove(toast); a(); }); b.Margin = new Thickness(18, 0, 0, 0); b.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); }
            var t = T(s, 14.5, FontWeights.Medium, "Bg"); t.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(t); toast = new Border { Child = d, CornerRadius = new CornerRadius(8), Padding = new Thickness(18, 11, 18, 11), Margin = new Thickness(30, 0, 30, 22), MaxWidth = 720, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center }; toast.SetResourceReference(Border.BackgroundProperty, "Text"); Grid.SetColumn(toast, 1); Panel.SetZIndex(toast, 5); root.Children.Add(toast);
            var me = toast; toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(act == null ? 5 : 10) }; toastTimer.Tick += (o, e) => { ((DispatcherTimer)o).Stop(); root.Children.Remove(me); }; toastTimer.Start();
        }
    }
}
