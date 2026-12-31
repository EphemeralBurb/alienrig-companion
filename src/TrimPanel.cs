using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace RigTrim
{
    /// <summary>What one row shows. The switch and the options read from here, so a change that fails moves them back.</summary>
    public sealed class Line : INotifyPropertyChanged
    {
        public readonly List<Target> Parts;
        public Change[] Undo;
        static int _n; readonly string _group = "g" + ++_n;
        public Line(List<Target> parts, bool service = false) { Parts = parts; _service = service; }
        readonly bool _service; // on the Services page each service keeps its own name
        public Line(Change[] c) { Parts = new List<Target>(); Undo = c; }

        public event PropertyChangedEventHandler PropertyChanged;
        public void Fresh() { var h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(null)); }

        Target One { get { return Parts[0]; } }
        public string Group { get { return _group; } }
        public string Title { get { return Undo != null ? (Undo[0].Group != "" ? Undo[0].Group : Undo[0].Name) : _service ? One.Name : One.Family ?? One.Name; } }
        public Level Level { get { return Undo != null || Parts.Count == 0 ? Level.Normal : One.Level; } }
        public string Tag { get { switch (Level) { case Level.Quick: return "Not Needed"; case Level.Optional: return "Optional"; case Level.Caution: return "Keep On"; case Level.Locked: return "Locked"; default: return Parts.Count == 0 || One.Kind == Kind.Setting ? "" : One.Missing ? "Leftover" : "Your Choice"; } } }
        public string TagTip { get { switch (Level) { case Level.Quick: return "Safe to turn off."; case Level.Optional: return "Turn it off if you do not use it."; case Level.Caution: return "Something may stop working without it."; case Level.Locked: return "Windows needs it, so this app does not change it."; default: return "This app cannot tell if you need it."; } } }
        /// <summary>What it does and what happens without it, in one text.</summary>
        public string Story { get { return Undo != null || One.Off == "" ? Note : Note + (On ? "\nIf off: " : "\nNow it is off: ") + One.Off; } }
        /// <summary>How it starts and which file runs.</summary>
        public string Detail { get { var f = Parts.Select(p => Explain.FileName(p.File)).Where(x => x != "").Distinct(StringComparer.OrdinalIgnoreCase).ToList(); if (Parts.Count > 0 && One.Kind == Kind.Setting) return One.About; return Where + (f.Count == 0 ? "" : " · " + string.Join(", ", f.Take(3)) + (f.Count > 3 ? "…" : "")); } }
        public Visibility TagShown { get { return Tag == "" ? Visibility.Collapsed : Visibility.Visible; } }
        public bool On { get { return Parts.Any(p => p.Kind == Kind.Service ? States.Start(p.State) == 2 || p.Running && p.On : p.On); } }
        public bool CanChange { get { return Level != Level.Locked; } }
        public Visibility ChangeShown { get { return CanChange ? Visibility.Visible : Visibility.Collapsed; } }
        public Visibility LockShown { get { return CanChange ? Visibility.Collapsed : Visibility.Visible; } }
        public bool IsAuto { get { return States.Start(One.State) == 2; } }
        public bool IsManual { get { return States.Start(One.State) == 3; } }
        public bool IsOff { get { return States.Start(One.State) == 4; } }
        public string StartWords { get { return States.Words(Kind.Service, One.State); } }

        public string Note
        {
            get
            {
                if (Undo != null)
                    return string.Join(", ", Undo.GroupBy(c => (c.Kind == Kind.Service ? "service" : c.Kind == Kind.Task ? "task" : c.Kind == Kind.Setting ? "option" : "startup entry") + "|" + States.Words(c.Kind, c.Before) + " → " + States.Words(c.Kind, c.After))
                        .Select(g => { var p = g.Key.Split('|'); int n = g.Count(); return (n == 1 ? char.ToUpper(p[0][0]) + p[0].Substring(1) : n + " " + (p[0] == "startup entry" ? "startup entries" : p[0] + "s")) + ": " + p[1]; }));
                return One.Note != "" ? One.Note : Where;
            }
        }
        /// <summary>How it starts, such as "Startup entry and 2 services".</summary>
        public string Where
        {
            get
            {
                if (Parts.Count > 0 && One.Kind == Kind.Setting) return "Windows option"; int s = Parts.Count(p => p.Kind == Kind.Service), t = Parts.Count(p => p.Kind == Kind.Task), e = Parts.Count - s - t; var w = new List<string>();
                if (e > 0) w.Add(e == 1 ? "startup entry" : e + " startup entries"); if (t > 0) w.Add(t == 1 ? "scheduled task" : t + " scheduled tasks"); if (s > 0) w.Add(s == 1 ? "service" : s + " services");
                string all = w.Count == 3 ? w[0] + ", " + w[1] + " and " + w[2] : string.Join(" and ", w); return all == "" ? "" : char.ToUpper(all[0]) + all.Substring(1);
            }
        }
        public string Tip
        {
            get { return Story + (Note == Where ? "" : "\n" + Where + ".") + string.Concat(Parts.Take(6).Select(p => "\n\n" + p.Name + (p.Kind == Kind.Service ? " (" + p.Id + ")" : "") + (p.Path == "" ? "" : "\n" + (p.Path.Length > 160 ? p.Path.Substring(0, 160) + "…" : p.Path)))); }
        }
        public string State
        {
            get
            {
                if (Parts.Count == 0) return "";
                if (Parts.Count == 1 && One.Kind == Kind.Service) return !One.Running ? "Stopped" : One.Memory > 0 ? "Running · " + Size(One.Memory) : "Running";
                return On ? "On" : "Off";
            }
        }
        public string When { get { return Undo == null ? "" : Undo[0].When.ToLocalTime().ToString("MMM d, h:mm tt", System.Globalization.CultureInfo.InvariantCulture); } }
        public string Letter { get { return Image != null || Title == "" ? "" : Title.Substring(0, 1).ToUpperInvariant(); } }
        public ImageSource Image { get; set; }

        public static string Size(long b) { return b >= 1L << 30 ? (b / (double)(1L << 30)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB" : Math.Max(1, b >> 20) + " MB"; }
    }

    /// <summary>The Optimize page: what starts with Windows, its services and a few options, each with a way back. Nothing is read until the page is opened.</summary>
    public sealed class TrimPanel
    {
        readonly ISystem _sys; Engine _engine; readonly Grid _w;
        List<Target> _all = new List<Target>(); List<Line> _startup = new List<Line>(), _services = new List<Line>(), _windows = new List<Line>();
        TextBox _findStartup, _findService; string _filter = "Suggested"; bool _busy; List<Change> _last = new List<Change>(); TaskCompletionSource<bool> _answer;
        public FrameworkElement View { get { return _w; } }

        T F<T>(string name) where T : class { return (T)_w.FindName(name); }
        TextBlock Text(string name) { return F<TextBlock>(name); }

        readonly M15Control.DiskPanel _disk;
        internal M15Control.DiskPanel Disk { get { return _disk; } }

        internal TrimPanel(ISystem sys, M15Control.DiskPanel disk = null)
        {
            _sys = sys; _disk = disk;
            using (var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("Optimize.xaml"))) _w = (Grid)XamlReader.Parse(r.ReadToEnd());
            if (disk != null) F<Border>("PageDisk").Child = disk.View;
            Wire();
        }

        /// <summary>The page was opened. The first time it looks at the computer.</summary>
        public async void Open() { if (_engine == null && !_busy) await Reload(); }

        /// <summary>After an unexpected error, so the page does not stay locked.</summary>
        public void Reset() { _busy = false; F<Button>("Refresh").IsEnabled = true; }

        /// <summary>Whether RigTrim's task or this one is on. Known after Keeper.Update.</summary>
        public bool Keep { set { F<CheckBox>("Keep").IsChecked = value; } }

        public void Tab(string page) { F<RadioButton>("Nav" + page).IsChecked = true; }
        static readonly string[] Tabs = { "Quick", "Startup", "Services", "Windows", "Disk", "Changes" };

        void Wire()
        {
            foreach (string page in Tabs) { string p = page; F<RadioButton>("Nav" + p).Checked += (s, e) => Show(p); }
            F<FrameworkElement>("PageQuick").SizeChanged += (s, e) => FitMore(); F<Border>("PlanBox").SizeChanged += (s, e) => FitMore();
            _findStartup = Find(F<Border>("FindStartupHost"), () => FillStartup()); _findService = Find(F<Border>("FindServiceHost"), () => FillServices());
            foreach (RadioButton f in F<StackPanel>("Filters").Children) { var b = f; b.Checked += (s, e) => { _filter = (string)b.Tag; FillServices(); }; }
            F<Button>("Refresh").Click += async (s, e) => { if (F<RadioButton>("NavDisk").IsChecked == true) { if (_disk != null) _disk.Again(); return; } if (!_busy) await Reload(); };
            F<Button>("Go").Click += async (s, e) => await Optimize();
            F<Button>("UndoLast").Click += async (s, e) => await UndoThese(_last);
            F<Button>("UndoAll").Click += async (s, e) =>
            {
                if (_busy || _engine == null || _engine.Changes.Count == 0) return;
                if (await Confirm("Undo Everything?", _engine.Changes.Count == 1 ? "The change goes back to how it was before." : "All " + _engine.Changes.Count + " changes go back to how they were before.", "Undo All")) await UndoThese(_engine.Changes.Values.ToList());
            };
            foreach (string list in new[] { "StartupList", "MoreList", "WindowsList" })
                F<ListBox>(list).AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(async (s, e) => { var b = e.OriginalSource as CheckBox; if (b != null) await Switch((Line)b.DataContext); }));
            F<ListBox>("ServiceList").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(async (s, e) => { var b = e.OriginalSource as RadioButton; if (b != null) await SetStart((Line)b.DataContext, int.Parse((string)b.Tag)); }));
            F<ListBox>("ChangeList").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(async (s, e) => { var b = e.OriginalSource as Button; if (b != null) await UndoThese(((Line)b.DataContext).Undo.ToList()); }));
            F<Button>("AskYes").Click += (s, e) => Answer(true); F<Button>("AskNo").Click += (s, e) => Answer(false);
            var keep = F<CheckBox>("Keep");
            keep.Click += async (s, e) =>
            {
                bool on = keep.IsChecked == true; keep.IsEnabled = false;
                string bad = _sys is WindowsSystem ? await Task.Run(() => Keeper.Set(on)) : null;
                keep.IsEnabled = true; if (bad != null) { keep.IsChecked = !on; Say("Keep It Off", bad); }
            };
            _w.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && F<Grid>("Ask").Visibility == Visibility.Visible) { Answer(false); e.Handled = true; } };
        }

        static DoubleAnimation Ease(double? from, double to, int ms) { return new DoubleAnimation { From = from, To = to, Duration = TimeSpan.FromMilliseconds(ms), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }; }
        static void Enter(FrameworkElement e, double dy) { M15Control.Motion.Enter(e, 0, dy); }

        TextBox Find(Border host, Action changed)
        {
            var hint = new TextBlock { Text = "Search", VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false }; hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            var box = new TextBox { Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(-2, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(box, "Search");
            box.SetResourceReference(Control.ForegroundProperty, "Text"); box.SetResourceReference(TextBoxBase.CaretBrushProperty, "Text");
            var icon = new System.Windows.Shapes.Path { Data = (Geometry)_w.Resources["IconFind"], Width = 16, Height = 16, StrokeThickness = 1.4, Margin = new Thickness(0, 0, 9, 0) }; icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Muted");
            var g = new Grid(); g.Children.Add(hint); g.Children.Add(box); var d = new DockPanel(); d.Children.Add(icon); d.Children.Add(g);
            host.Child = d; host.CornerRadius = new CornerRadius(9); host.Padding = new Thickness(12, 0, 10, 0); host.SetResourceReference(Border.BackgroundProperty, "Panel");
            var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) }; wait.Tick += (s, e) => { wait.Stop(); changed(); };
            box.TextChanged += (s, e) => { hint.Visibility = box.Text == "" ? Visibility.Visible : Visibility.Collapsed; wait.Stop(); wait.Start(); };
            return box;
        }

        void Show(string page)
        {
            foreach (string p in Tabs) F<FrameworkElement>("Page" + p).Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
            Func<string, bool, bool> v = (n, on) => { F<FrameworkElement>(n).Visibility = on ? Visibility.Visible : Visibility.Collapsed; return on; };
            if (page == "Disk" && _disk != null) _disk.Open(); v("Refresh", page == "Quick" || page == "Disk"); v("FindStartupHost", page == "Startup"); v("FindServiceHost", page == "Services"); v("UndoAll", page == "Changes");
            Enter(F<FrameworkElement>("Page" + page), 10);
        }

        Task<bool> Confirm(string title, string text, string yes, bool ask = true)
        {
            Answer(false);
            Text("AskTitle").Text = title; Text("AskText").Text = text; F<Button>("AskYes").Content = yes; F<Button>("AskNo").Visibility = ask ? Visibility.Visible : Visibility.Collapsed;
            F<Grid>("Ask").Visibility = Visibility.Visible; Enter(F<Border>("AskBox"), 14);
            var mine = _answer = new TaskCompletionSource<bool>();
            var focus = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) }; focus.Tick += (s, e) => { focus.Stop(); if (_answer == mine) F<Button>("AskYes").Focus(); }; focus.Start(); // after the movement, or the focus frame stays behind
            return mine.Task;
        }
        void Answer(bool yes) { F<Grid>("Ask").Visibility = Visibility.Collapsed; var a = _answer; _answer = null; if (a != null) a.TrySetResult(yes); }
        void Say(string title, string text) { var t = Confirm(title, text, "OK", false); }

        // ---- Data

        async Task Reload(bool headline = true)
        {
            _busy = true; F<Button>("Go").IsEnabled = false; F<Button>("Refresh").IsEnabled = false;
            // The changes are read again too: Keep It Off or an old copy of RigTrim may have been at work.
            Engine engine = null; var all = await Task.Run(() => { engine = new Engine(_sys); return engine.Scan(); }); _engine = engine;
            _all = all; Fill(); if (headline) Headline();
            _busy = false; F<Button>("Refresh").IsEnabled = true;
            LoadIcons();
        }

        void Fill()
        {
            _startup = Groups.Startup(_all, _engine.Changes).Select(g => new Line(g)).OrderBy(l => Rank(l)).ThenBy(l => l.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            _windows = _all.Where(t => t.Kind == Kind.Setting).Select(t => new Line(new List<Target> { t })).ToList(); F<ListBox>("WindowsList").ItemsSource = _windows;
            _services = _all.Where(t => t.Kind == Kind.Service).Select(t => new Line(new List<Target> { t }, true)).OrderBy(l => l.Level).ThenBy(l => l.Parts[0].Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            FillStartup(); FillServices(); FillChanges(); Stats(); FillPlan(true);
        }
        static int Rank(Line l) { return !l.On ? 9 : (int)l.Level; }

        static bool Has(Line l, string text) { return text == "" || new[] { l.Title, l.Note, l.Tip }.Any(x => x.IndexOf(text, StringComparison.CurrentCultureIgnoreCase) >= 0); }
        static void Empty(TextBlock t, bool show, string text) { t.Text = text; t.Visibility = show ? Visibility.Visible : Visibility.Collapsed; }

        void FillStartup()
        {
            string f = _findStartup.Text.Trim(); var rows = _startup.Where(l => Has(l, f)).ToList();
            F<ListBox>("StartupList").ItemsSource = rows; Empty(Text("StartupEmpty"), rows.Count == 0, f == "" ? "No apps start with Windows." : "Nothing matches “" + f + "”.");
        }

        void FillServices()
        {
            string f = _findService.Text.Trim(); Func<Line, bool> ok;
            switch (_filter)
            {
                case "Suggested": ok = l => l.Level <= Level.Optional && (l.Parts[0].Active || _engine != null && _engine.Changes.ContainsKey(l.Parts[0].Key)); break;
                case "Running": ok = l => l.Parts[0].Running; break;
                case "Other": ok = l => l.Parts[0].Company.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) < 0; break;
                case "Off": ok = l => !l.Parts[0].On; break;
                default: ok = l => true; break;
            }
            var rows = _services.Where(l => ok(l) && Has(l, f)).ToList();
            F<ListBox>("ServiceList").ItemsSource = rows; Text("ServiceCount").Text = rows.Count + (rows.Count == 1 ? " service" : " services");
            Empty(Text("ServiceEmpty"), rows.Count == 0, f != "" ? "Nothing matches “" + f + "” in this list." : "Nothing here.");
        }

        void FillChanges()
        {
            var rows = _engine.Changes.Values.GroupBy(c => c.Group != "" ? c.Group : c.Key).Select(g => new Line(g.OrderByDescending(c => c.When).ToArray())).OrderByDescending(l => l.Undo[0].When).ToList();
            F<ListBox>("ChangeList").ItemsSource = rows; Text("ChangeEmpty").Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed; F<Button>("UndoAll").IsEnabled = rows.Count > 0;
        }

        void Stats()
        {
            long used, total; _sys.Memory(out used, out total);
            Text("StatApps").Text = _startup.Count(l => l.On).ToString(); Text("StatServices").Text = _all.Count(t => t.Kind == Kind.Service && t.Running).ToString();
            Text("StatMemory").Text = (used / (double)(1L << 30)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " / " + Math.Round(total / (double)(1L << 30)) + " GB";
        }

        List<Line> _plan = new List<Line>(); readonly HashSet<string> _skip = new HashSet<string>();
        void FillPlan(bool list = false)
        {
            if (list) { var more = _startup.Where(l => l.On && l.Level == Level.Optional).ToList(); F<ListBox>("MoreList").ItemsSource = more; FitMore(); }
            _plan = Groups.Plan(_all).Select(g => new Line(g)).ToList(); var host = F<StackPanel>("Plan"); host.Children.Clear();
            foreach (var l in _plan)
            {
                var line = l; var title = new TextBlock { Text = l.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
                var note = new TextBlock { Text = l.Note + (l.Parts[0].Off == "" ? "" : " If off: " + l.Parts[0].Off), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) }; note.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                var where = new TextBlock { Text = l.Where, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 4, 0) }; where.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); DockPanel.SetDock(where, Dock.Right);
                var body = new DockPanel(); body.Children.Add(where); body.Children.Add(new StackPanel { Children = { title, note } });
                var c = new CheckBox { Style = (Style)_w.Resources["Tick"], Content = body, IsChecked = !_skip.Contains(l.Title), ToolTip = l.Tip }; System.Windows.Automation.AutomationProperties.SetName(c, l.Title);
                c.Click += (s, e) => { if (c.IsChecked == true) _skip.Remove(line.Title); else _skip.Add(line.Title); if (!_busy) Headline(); };
                host.Children.Add(c);
            }
            F<Border>("PlanBox").Visibility = _plan.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>The optional apps show only if at least one fits whole.</summary>
        void FitMore()
        {
            double used = 0; foreach (FrameworkElement e in F<DockPanel>("PageQuick").Children) if (e != F<FrameworkElement>("MoreBox") && e.Visibility == Visibility.Visible) used += e.ActualHeight + e.Margin.Top + e.Margin.Bottom;
            var plan = F<Border>("PlanBox"); double most = Math.Floor(Math.Max(120, F<FrameworkElement>("PageQuick").ActualHeight - used + (plan.IsVisible ? plan.ActualHeight : 0))); if (plan.IsVisible && plan.MaxHeight != most) plan.MaxHeight = most;
            F<FrameworkElement>("MoreBox").Visibility = F<ListBox>("MoreList").Items.Count > 0 && F<FrameworkElement>("PageQuick").ActualHeight - used > 130 ? Visibility.Visible : Visibility.Collapsed;
        }

        List<Line> Picked { get { return _plan.Where(l => !_skip.Contains(l.Title)).ToList(); } }

        void Headline()
        {
            int n = Picked.Count; F<Button>("Go").IsEnabled = n > 0; F<Button>("UndoLast").Visibility = Visibility.Collapsed;
            if (_plan.Count == 0) { Text("Headline").Text = "Nothing left to turn off."; Text("Subline").Text = "The other tabs have more options, one by one."; }
            else { Text("Headline").Text = n == 0 ? "Nothing selected." : n == 1 ? "1 thing you do not need is running." : n + " things you do not need are running."; Text("Subline").Text = "Optimize turns them off now and stops them from starting with Windows. Nothing is uninstalled, and you can undo it."; }
        }

        // ---- Actions

        async Task Optimize()
        {
            var picked = Picked; if (_busy || picked.Count == 0) return;
            _busy = true; _last = new List<Change>(); F<Button>("Go").IsEnabled = F<Button>("Refresh").IsEnabled = false; F<StackPanel>("Plan").IsEnabled = false;
            var targets = picked.SelectMany(l => l.Parts).ToList(); long before, after, total; _sys.Memory(out before, out total);
            var bar = (ScaleTransform)F<Border>("Bar").RenderTransform; F<Grid>("BarHost").Visibility = Visibility.Visible; bar.BeginAnimation(ScaleTransform.ScaleXProperty, Ease(0, 0.03, 100));
            Text("Headline").Text = "Optimizing…";
            var known = new HashSet<string>(_engine.Changes.Keys);
            Report r;
            try
            {
                r = await Task.Run(() => _engine.TurnOff(targets, (t, n) => _w.Dispatcher.BeginInvoke((Action)(() =>
                {
                    Text("Subline").Text = "Turning off " + t.Name; bar.BeginAnimation(ScaleTransform.ScaleXProperty, Ease(null, Math.Min(0.97, (n + 1.0) / (targets.Count + 1)), 300));
                }))));
                bar.BeginAnimation(ScaleTransform.ScaleXProperty, Ease(null, 1, 250)); await Task.Delay(500);
            }
            finally { F<Grid>("BarHost").Visibility = Visibility.Hidden; F<StackPanel>("Plan").IsEnabled = true; _busy = false; }
            _last = _engine.Changes.Values.Where(c => !known.Contains(c.Key)).ToList();
            await Reload(false); _sys.Memory(out after, out total);

            int apps = picked.Count(l => l.Parts.Any(p => r.Items.Any(i => i.Target == p && i.Ok))); var bad = r.Failed;
            Text("Headline").Text = apps == 0 ? "Nothing was changed." : apps == 1 ? "Done. 1 thing turned off." : "Done. " + apps + " things turned off.";
            var say = new List<string>();
            if (r.Stopped > 0) say.Add(r.Stopped == 1 ? "1 service stopped." : r.Stopped + " services stopped.");
            if (before - after > 20L << 20) say.Add(Line.Size(before - after) + " of memory freed.");
            if (r.NeedsRestart) say.Add("Some services stop at the next restart.");
            if (r.NetworkRestored) say.Add("The network went down, so its services were turned back on.");
            foreach (var b in bad.Take(3)) say.Add(b.Target.Name + ": " + b.Problem);
            if (bad.Count > 3) say.Add("And " + (bad.Count - 3) + " more that could not be changed.");
            if (say.Count == 0) say.Add("They will not start with Windows again.");
            Text("Subline").Text = string.Join(" ", say); F<Button>("UndoLast").Visibility = _last.Count > 0 ? Visibility.Visible : Visibility.Collapsed; F<Button>("Go").IsEnabled = Picked.Count > 0;
            Enter(Text("Headline"), 6); Enter(Text("Subline"), 6);
        }

        async Task UndoThese(List<Change> list)
        {
            if (_busy || list.Count == 0) return; _busy = true;
            var bad = await Task.Run(() => list.Select(c => new { c.Name, Problem = _engine.Undo(c) }).Where(x => x.Problem != "").ToList());
            await Reload(); if (bad.Count > 0) Say("Some Things Could Not Be Put Back", string.Join("\n", bad.Take(6).Select(b => b.Name + ": " + b.Problem)));
        }

        async Task Switch(Line l)
        {
            if (_busy) { l.Fresh(); return; }
            bool off = l.On;
            if (off && l.Level == Level.Caution && !await Confirm("Turn Off " + l.Title + "?", l.Note + (l.Parts[0].Off == "" ? "" : "\n\nIf off: " + l.Parts[0].Off), "Turn Off")) { l.Fresh(); return; }
            _busy = true; string bad = "";
            await Task.Run(() =>
            {
                if (off) { var r = _engine.TurnOff(l.Parts.Where(p => p.On).ToList()); bad = string.Join("\n", r.Failed.Select(o => (l.Parts.Count > 1 ? o.Target.Name + ": " : "") + o.Problem)); }
                else bad = string.Join("\n", TurnOnParts(l).Select(p => new { p.Name, Problem = _engine.TurnOn(p) }).Where(x => x.Problem != "").Select(x => (l.Parts.Count > 1 ? x.Name + ": " : "") + x.Problem));
            });
            _busy = false; Refreshed(l); if (bad != "") Say("It Could Not Be Changed", bad);
        }

        /// <summary>If this app turned some parts off, only those come back. A part that was already off stays off.</summary>
        List<Target> TurnOnParts(Line l) { var mine = l.Parts.Where(p => _engine.Changes.ContainsKey(p.Key)).ToList(); return mine.Count > 0 ? mine : l.Parts.Where(p => !p.On).ToList(); }

        async Task SetStart(Line l, int start)
        {
            var t = l.Parts[0]; if (_busy || States.Start(t.State) == start) { l.Fresh(); return; }
            if (start == 4 && t.Level == Level.Caution && !await Confirm("Turn Off " + t.Name + "?", l.Note + (t.Off == "" ? "" : "\n\nIf off: " + t.Off) + (t.Company.StartsWith("Microsoft") ? "\n\nIt is part of Windows and not on the safe list. If something stops working, undo it in Changes." : ""), "Turn Off")) { l.Fresh(); return; }
            _busy = true; string bad = ""; bool restart = false;
            await Task.Run(() =>
            {
                if (start == 4) { var o = _engine.TurnOff(new[] { t }).Items[0]; bad = o.Problem; restart = o.NeedsRestart; return; }
                Change c; bool back = _engine.Changes.TryGetValue(t.Key, out c) && States.Start(c.Before) == start;
                bad = back ? _engine.Undo(c) : _engine.Set(t, start + ":0"); t.State = _sys.Read(Kind.Service, t.Id) ?? t.State; t.Running = _sys.IsRunning(t.Id);
            });
            _busy = false; Refreshed(l); if (bad != "") Say("It Could Not Be Changed", bad); else if (restart) Say(t.Name, "It is off, but it did not stop. It stops at the next restart.");
        }

        /// <summary>After one change: the lists keep their order and place, so the row does not jump away from the mouse.</summary>
        void Refreshed(Line changed)
        {
            foreach (var p in changed.Parts) if (!p.Running) p.Memory = 0;
            foreach (var l in _startup.Concat(_services).Concat(_windows)) if (l == changed || l.Parts.Any(p => changed.Parts.Contains(p))) l.Fresh();
            FillChanges(); Stats(); FillPlan(); Headline();
        }

        async void LoadIcons()
        {
            var rows = _startup.Where(l => l.Image == null).ToList(); if (!(_sys is WindowsSystem)) return;
            foreach (var l in rows)
            {
                var part = l.Parts.FirstOrDefault(p => p.Kind != Kind.Service && p.Kind != Kind.Store) ?? l.Parts[0]; if (part.Kind == Kind.Store) continue;
                var img = await Task.Run(() =>
                {
                    try
                    {
                        string f = WindowsSystem.Exe(part.Path); if (!M15Control.Guard.Here(f) || !File.Exists(f)) return null;
                        using (var i = System.Drawing.Icon.ExtractAssociatedIcon(f)) { var b = Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); b.Freeze(); return b; }
                    }
                    catch (Exception) { return null; }
                });
                if (img != null) { l.Image = img; l.Fresh(); }
            }
        }
    }
}
