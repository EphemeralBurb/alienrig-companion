using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace M15Control
{
    /// <summary>What changes by itself while one program is open. "" = that part is left alone.</summary>
    public class AppProfile
    {
        public string Exe { get; set; }     // process name, without .exe
        public string Name { get; set; }
        public string File_ { get; set; }   // for its icon
        public bool Front { get; set; }     // only while its window is in front
        public string Fan { get; set; }
        public string Light { get; set; }
        public string Boost { get; set; }
        public int Watts { get; set; }      // 0 = left alone, -1 = no limit
        public string Live { get; set; }    // readings on the keys
        public string Halo { get; set; }    // a word of RearLight
        public string Head { get; set; }
        public string Id { get; set; }      // only the ones in the list of profiles, not the programs
        public string Use { get; set; }     // the Id of one of those, whose settings count instead of these
        [System.Runtime.Serialization.IgnoreDataMember] public string Hint { get; set; }

        public void Clean() { Name = string.IsNullOrEmpty(Name) ? Exe : Name; Fan = Fan ?? ""; Light = Light ?? ""; Boost = BoostMode.Valid(Boost) ? Boost : ""; File_ = File_ ?? ""; Watts = Watts < 0 ? -1 : Watts == 0 ? 0 : Math.Max(10, Math.Min(150, Watts)); Live = Ready.Live.Any(l => l[0] == Live) ? Live : ""; Use = Use ?? ""; Exe = Exe ?? ""; Halo = Rear(Halo); Head = Rear(Head); }
        static string Rear(string word) { var l = RearLight.Read(word); return l == null ? "" : l.Word; }
        public bool Empty { get { return Fan == "" && Light == "" && Boost == "" && Watts == 0 && Live == "" && Halo == "" && Head == "" && Use == ""; } }

        /// <summary>Everything it changes, from another one. Not its name.</summary>
        public AppProfile Take(AppProfile o) { Fan = o.Fan; Light = o.Light; Boost = o.Boost; Watts = o.Watts; Live = o.Live; Halo = o.Halo; Head = o.Head; return this; }

        /// <summary>The first of the list that applies. While the window of this app is in front, the current one stays, or changing it would switch it off.</summary>
        public static AppProfile Pick(IList<AppProfile> all, ICollection<string> open, string front, bool mine, AppProfile now)
        {
            return all.FirstOrDefault(p => !p.Empty && open.Contains(p.Exe) && (!p.Front || string.Equals(front, p.Exe, StringComparison.OrdinalIgnoreCase) || mine && p == now));
        }
    }

    public sealed class OpenApp { public string Exe, Name, File_ = ""; public ImageSource Icon; }

    public interface IApps
    {
        /// <summary>Programs with a window.</summary>
        List<OpenApp> Windows();
        HashSet<string> Running();
        /// <summary>Process name of the window in front, "" = nobody knows.</summary>
        string Front(out bool mine);
    }

    public sealed class FakeApps : IApps
    {
        public HashSet<string> Open = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "chrome" }; public string InFront = "chrome"; public bool Mine;
        public List<OpenApp> Windows() { return new[] { "Google Chrome|chrome", "Blender|blender", "Spotify|Spotify", "Visual Studio Code|Code", "Discord|Discord", "Steam|steam", "OBS Studio|obs64", "Notepad|notepad" }.Select(x => x.Split('|')).Select(x => new OpenApp { Name = x[0], Exe = x[1] }).ToList(); }
        public HashSet<string> Running() { return Open; }
        public string Front(out bool mine) { mine = Mine; return InFront; }
    }

    /// <summary>Asks Windows which programs are open. It never looks at window titles or contents.</summary>
    public sealed class WindowsApps : IApps
    {
        static readonly HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "explorer", "TextInputHost", "ApplicationFrameHost", "SystemSettings", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "LockApp" };

        public List<OpenApp> Windows()
        {
            var all = new Dictionary<string, OpenApp>(StringComparer.OrdinalIgnoreCase); int me = Process.GetCurrentProcess().Id;
            foreach (var p in Process.GetProcesses()) using (p)
                try
                {
                    if (p.Id == me || p.MainWindowHandle == IntPtr.Zero || all.ContainsKey(p.ProcessName) || Skip.Contains(p.ProcessName)) continue;
                    all[p.ProcessName] = Describe(p.ProcessName, PathOf(p.Id));
                }
                catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } // it closed meanwhile
            return all.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static OpenApp Describe(string exe, string file)
        {
            var a = new OpenApp { Exe = exe, Name = exe, File_ = file, Icon = IconOf(file) };
            try { if (Guard.Here(file) && File.Exists(file)) { string d = (FileVersionInfo.GetVersionInfo(file).FileDescription ?? "").Trim(); if (d.Length > 2 && d.Length < 40) a.Name = d; } } catch (IOException) { }
            return a;
        }

        public static ImageSource IconOf(string file)
        {
            try
            {
                if (!Guard.Here(file) || !File.Exists(file)) return null;
                using (var i = System.Drawing.Icon.ExtractAssociatedIcon(file)) { var b = Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); b.Freeze(); return b; }
            }
            catch (Exception) { return null; } // a letter takes its place
        }

        public HashSet<string> Running()
        {
            var r = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Process.GetProcesses()) using (p) try { r.Add(p.ProcessName); } catch (InvalidOperationException) { }
            return r;
        }

        public string Front(out bool mine)
        {
            int id; GetWindowThreadProcessId(GetForegroundWindow(), out id); mine = id == Process.GetCurrentProcess().Id;
            try { using (var p = Process.GetProcessById(id)) return p.ProcessName; } catch (ArgumentException) { return ""; } catch (InvalidOperationException) { return ""; }
        }

        public static string PathOf(int id)
        {
            IntPtr h = OpenProcess(0x1000, false, id); if (h == IntPtr.Zero) return "";
            try { var b = new StringBuilder(1024); int n = b.Capacity; return QueryFullProcessImageName(h, 0, b, ref n) ? b.ToString() : ""; } finally { CloseHandle(h); }
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int id);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int id);
        [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    }

    /// <summary>What the Profiles page needs from the rest of the app.</summary>
    public sealed class ProfileLinks
    {
        /// <summary>Pairs of id and name, in the order of the lists.</summary>
        public List<string[]> Fans, Lights;
        /// <summary>The one that counts now, also when a program or the battery started it.</summary>
        public Func<AppProfile> Now;
        /// <summary>Switches a profile on, "" = automatic.</summary>
        public Action<string> Use;
        /// <summary>The shortcut of a profile, "" = none.</summary>
        public Func<string, string> Keys;
        /// <summary>Waits for new keys for a profile. The other part shows what to do, and gets null at the end. Null instead of a profile stops it.</summary>
        public Action<string, Action<string>> AskKeys;
        /// <summary>What the user set in the other pages.</summary>
        public Func<AppProfile> Mine;
        public Func<bool> Low;
        /// <summary>Opens another page.</summary>
        public Action<string> Go;
        public Action Changed;
        public ColorPicker Picker;
        /// <summary>The laptop has a halo and an alienhead that the app can control.</summary>
        public Func<bool> Rear;
    }

    /// <summary>The Profiles page: all of them on the left, and everything about the chosen one on the right.</summary>
    public sealed class ProfilePanel
    {
        readonly Settings _set; readonly IApps _apps; readonly ProfileLinks _app; readonly Grid _view = new Grid(), _right = new Grid(); readonly UniformGrid _list = new UniformGrid { Columns = 1 }; readonly Button _add, _copy;
        readonly Dictionary<string, RadioButton> _rows = new Dictionary<string, RadioButton>(); readonly Dictionary<string, CheckBox> _on = new Dictionary<string, CheckBox>(); readonly Dictionary<string, TextBlock> _names = new Dictionary<string, TextBlock>(), _does = new Dictionary<string, TextBlock>(), _keys = new Dictionary<string, TextBlock>();
        readonly Dictionary<string, ImageSource> _icons = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase); readonly System.Windows.Threading.DispatcherTimer _soon = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        string _shown = Ready.Mine, _usedLast = ""; AppProfile _before; bool _sure; List<OpenApp> _seen = new List<OpenApp>(); bool _looking; double _wide; string _asks; Action _later;
        TextBlock _state; Button _turn, _key, _reset; Panel _starts; StackPanel _programs; TextBlock _title;
        public FrameworkElement View { get { return _view; } } public FrameworkElement Left { get { return _list; } } public FrameworkElement Right { get { return _right; } } public FrameworkElement AddButton { get { return _add; } }
        /// <summary>Which one the right side shows, "" = automatic.</summary>
        public string Shown { get { return _shown; } }

        public ProfilePanel(Settings set, IApps apps, ProfileLinks app)
        {
            _set = set; _apps = apps; _app = app; _soon.Tick += (s, e) => Now();
            _view.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); _view.RowDefinitions.Add(new RowDefinition()); _view.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(244) }); _view.ColumnDefinitions.Add(new ColumnDefinition());
            _add = Kit.Flat("New Profile", () => New("New Profile", _app.Mine())); _add.ToolTip = Ui.T("It starts with your fans, limits and lights as they are now."); _copy = Kit.Flat("Duplicate", () => { var p = Ready.Find(_set, _shown); if (p != null) New(p.Name + " Copy", p); }); foreach (var b in new[] { _add, _copy }) ToolTipService.SetShowOnDisabled(b, true);
            var head = new DockPanel { Height = 40, Margin = new Thickness(2, 0, 0, 10), Children = { Kit.At(_add, Dock.Right, 8), Kit.At(_copy, Dock.Right, 16), Kit.At(Kit.Title("Profiles"), Dock.Left, 0, 0, 18), Kit.Line("Switch one on here, with its key, or with a program.", Kit.Soft) } }; Grid.SetColumnSpan(head, 2); _view.Children.Add(head);
            var scroll = Kit.Scroll(_list); scroll.Margin = new Thickness(0, 0, 12, 0); scroll.SizeChanged += (s, e) => _list.MinHeight = e.NewSize.Height; _view.Children.Add(Kit.Cell(scroll, 1, 0)); _view.Children.Add(Kit.Cell(_right, 1, 1));
            _right.SizeChanged += (s, e) => { double w = e.NewSize.Width; if (_wide != 0 && Columns(w) == Columns(_wide) && w < 640 == _wide < 640 && w < 800 == _wide < 800) return; _wide = w; Shape(); };
            _usedLast = _set.Using; if (_usedLast != "") _shown = _usedLast; List(); Shape(); Mark();
        }

        static readonly Dictionary<string, string> Glyphs = new Dictionary<string, string> { { "", "\xE895" }, { Ready.Turbo, "\xE945" }, { "games", "\xE7FC" }, { "battery", "\xE83F" }, { "browse", "\xE774" }, { "night", "\xE708" }, { Ready.Mine, "\xE77B" } };
        static Border Glyph(string id, double size) { string g; if (!Glyphs.TryGetValue(id, out g)) g = "\xE734"; return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(9), Background = Draw.B(0x2A2D33), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = g, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = size * 0.46, Foreground = Draw.B(Kit.Text), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } }; }

        // ---------- the list ----------

        /// <summary>All of them have the same size and fill the height.</summary>
        void List()
        {
            _list.Children.Clear(); foreach (var d in new System.Collections.IDictionary[] { _rows, _on, _names, _does, _keys }) d.Clear(); Item("", "Automatic"); foreach (var p in Ready.Every(_set)) Item(p.Id, p.Name);
            bool full = _set.Made.Count >= Ready.Most; _add.IsEnabled = !full; _add.Opacity = full ? 0.45 : 1; if (full) _add.ToolTip = Ui.T("There is room for " + Ready.Most + " of your own. Delete one first."); else _add.ToolTip = Ui.T("It starts with your fans, limits and lights as they are now.");
        }

        void Item(string id, string name)
        {
            var title = _names[id] = new TextBlock { Text = Ui.T(name), FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }; var tip = _does[id] = Kit.Gray("", 12); tip.Margin = new Thickness(0, 2, 0, 0); tip.MaxHeight = 34; tip.TextTrimming = TextTrimming.CharacterEllipsis;
            var key = _keys[id] = new TextBlock { FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Right }; key.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            var on = _on[id] = Kit.Switch("", false, v => { _app.Use(v ? id : ""); Show(id); Mark(); }); on.HorizontalAlignment = HorizontalAlignment.Right; on.Margin = new Thickness(0, 1, -8, 0); System.Windows.Automation.AutomationProperties.SetName(on, name + " on");
            var low = new DockPanel { Children = { Kit.At(new StackPanel { Children = { on, key } }, Dock.Right, 8), tip } }; key.Margin = new Thickness(0, 3, 0, 0);
            var line = new DockPanel { Margin = new Thickness(7, 4, 4, 4), Children = { Kit.At(Glyph(id, 32), Dock.Left, 0, 0, 11), new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, low } } } };
            var r = Kit.Style(new RadioButton { GroupName = "profile shown", MinHeight = 68, Margin = new Thickness(0, 0, 0, 8), Content = line, HorizontalContentAlignment = HorizontalAlignment.Stretch }, "Tile"); r.Height = double.NaN; r.Click += (s, e) => Show(id); r.MouseDoubleClick += (s, e) => { if (e.OriginalSource is DependencyObject && !on.IsMouseOver) { _app.Use(_set.Using == id ? "" : id); Mark(); } };
            System.Windows.Automation.AutomationProperties.SetName(r, name); _rows[id] = r; _list.Children.Add(r);
        }

        /// <summary>Which one is on the right side. It does not switch it on.</summary>
        public void Show(string id) { if (_shown != id) { Leave(); _shown = id; Shape(); } Mark(); }

        void New(string name, AppProfile like) { Leave(); var p = Ready.Add(_set, name, like); if (p == null) return; _shown = p.Id; List(); Shape(); _app.Changed(); _app.AskKeys(null, null); Mark(); }

        /// <summary>Before something else is shown.</summary>
        void Leave() { Now(); _before = null; _sure = false; if (_asks != null) _app.AskKeys(null, null); }

        // ---------- one profile ----------

        static int Columns(double w) { return w < 640 ? 5 : w < 800 ? 7 : 9; }

        void Shape()
        {
            _right.Children.Clear(); _right.RowDefinitions.Clear(); _starts = null; _programs = null; _state = null; _reset = _key = null; if (_shown != "" && Ready.Find(_set, _shown) == null) _shown = ""; _copy.IsEnabled = _shown != "" && _set.Made.Count < Ready.Most; _copy.Opacity = _copy.IsEnabled ? 1 : 0.45;
            if (_shown == "") Automatic(); else One(); Programs(); Mark();
        }

        static Border Head(UIElement child) { var c = Kit.Card(child, 0, 0, 0, 10); c.Padding = new Thickness(14, 9, 14, 9); return c; }

        void One()
        {
            var p = Ready.Open(_set, _shown); string first = p.Name; bool small = _wide != 0 && _wide < 640, tight = _wide < 800; int keys = Columns(_wide == 0 ? 700 : _wide); Action done = () => { _before = null; _sure = false; Ready.Store(_set, p); Mark(); _app.Changed(); };
            var name = new TextBox { Text = p.Name, MaxLength = 24, Background = Brushes.Transparent, Foreground = Draw.B(Kit.Text), CaretBrush = Draw.B(Kit.Text), BorderThickness = new Thickness(0), Padding = new Thickness(6, 0, 6, 0), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalContentAlignment = VerticalAlignment.Center }; System.Windows.Automation.AutomationProperties.SetName(name, "Name of the profile"); name.ToolTip = Ui.T("Click to rename it.");
            name.LostKeyboardFocus += (s, e) => { string t = name.Text.Trim(); if (t == "") t = first; name.Text = t; if (t == p.Name) return; p.Name = t; done(); }; name.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) System.Windows.Input.Keyboard.ClearFocus(); };
            var box = new Border { Width = small ? 160 : 200, Height = 34, CornerRadius = new CornerRadius(8), Background = Draw.B(0x0F1012), Child = name, VerticalAlignment = VerticalAlignment.Center };
            _key = Kit.Flat("", () => _app.AskKeys(p.Id, say => { _asks = say; Mark(); })); _key.ToolTip = Ui.T("Click it, then press the new keys. The Fn keys of the laptop work too.");
            bool own = Ready.IsOwn(p.Id); _reset = own ? Kit.Flat("Delete", () => { if (!_sure) { _sure = true; Mark(); return; } Leave(); Ready.Delete(_set, p.Id); _shown = Ready.Mine; List(); Shape(); _app.Use(_set.Using); _app.AskKeys(null, null); _app.Changed(); })
                : Kit.Flat("Reset", () => { Now(); if (_before != null) { Ready.Store(_set, _before); _before = null; } else { _before = Ready.Open(_set, p.Id); if (p.Id == Ready.Mine) _before = _set.Mine; Ready.Reset(_set, p.Id); } Shape(); _app.Changed(); });
            ToolTipService.SetShowOnDisabled(_reset, true); _turn = Kit.Flat("Turn On", () => { _app.Use(_set.Using == p.Id ? "" : p.Id); Mark(); }); _turn.SetResourceReference(Control.BackgroundProperty, "AccentSoft"); _turn.MinWidth = 86;
            _state = Kit.Gray("", 12.5); _state.VerticalAlignment = VerticalAlignment.Center; _state.Margin = new Thickness(12, 0, 8, 0); _state.MaxHeight = 36; _state.TextTrimming = TextTrimming.CharacterEllipsis;
            for (int i = 0; i < 3; i++) _right.RowDefinitions.Add(new RowDefinition { Height = i == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            _right.Children.Add(Head(new DockPanel { Children = { Kit.At(Glyph(p.Id, 34), Dock.Left, 0, 0, 10), Kit.At(box, Dock.Left), Kit.At(_turn, Dock.Right, 8), Kit.At(_reset, Dock.Right, 8), Kit.At(_key, Dock.Right), _state } }));

            var body = new Grid(); body.RowDefinitions.Add(new RowDefinition()); body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var power = Row(small ? new[] { 1.0, 1, 1.5 } : tight ? new[] { 1.0, 1, 1 } : new[] { 1.0, 1, 1.3 }, Options("Fans", Same(_app.Fans), p.Fan, small ? 2 : 3, v => { p.Fan = v; done(); }), Options("Processor Boost", Ready.Boosts.Select(b => new[] { b[0], b[1].Replace("Up to ", "").Replace("Custom, From Power", "Custom"), b[0] == BoostMode.Custom ? "The clocks that you set in Power." : b[1] }), p.Boost, small ? 2 : 3, v => { p.Boost = v; done(); }), Options("CPU Power", Ready.Watts, p.Watts.ToString(), tight ? 3 : 4, v => { p.Watts = int.Parse(v); done(); }));
            var live = Options("Live Info on Keys", Ready.Live, p.Live, tight ? 2 : 3, v => { p.Live = v; done(); }); var says = Kit.Gray("Temperature colors the row of numbers, and Battery fills the top row with the charge.", 12); says.Margin = new Thickness(2, 6, 0, 0); live.Children.Add(says);
            FrameworkElement keyboard = small ? Pick("Keyboard", Same(_app.Lights), p.Light, 4, v => { p.Light = v; done(); }) : Options("Keyboard", Same(_app.Lights), p.Light, keys, v => { p.Light = v; done(); }); keyboard.Margin = new Thickness(0, 0, 0, 10);
            var lights = new StackPanel { Children = { keyboard, _app.Rear() ? (FrameworkElement)Row(new[] { 1.0, 1, 1 }, Rear("Halo", p.Halo, tight, v => { p.Halo = v; done(); }), Rear("Alienhead", p.Head, tight, v => { p.Head = v; done(); }), live) : live } };
            var a = Kit.Card(power, 0, 0, 0, 10); var b2 = Kit.Card(lights, 0, 0, 0, 10); a.Padding = b2.Padding = tight ? new Thickness(16, 7, 16, 8) : new Thickness(16, 11, 16, 13); power.VerticalAlignment = lights.VerticalAlignment = VerticalAlignment.Center; body.Children.Add(a); body.Children.Add(Kit.Cell(b2, 1, 0));
            var scroll = Kit.Scroll(body); scroll.SizeChanged += (s, e) => Spread(body, e.NewSize); _right.Children.Add(Kit.Cell(scroll, 1, 0));

            _starts = new StackPanel { Orientation = Orientation.Horizontal, MinHeight = 32 }; var more = Kit.Flat("Add Program", null); more.Click += (s, e) => Offer(more, p.Id); var foot = Kit.Card(new DockPanel { Children = { Kit.At(Kit.H("Starts With", 13), Dock.Left, 2, 0, 14), Kit.At(more, Dock.Right, 10), new ScrollViewer { Content = _starts, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false } } }); foot.Padding = new Thickness(14, 8, 14, 8); foot.MinHeight = 50; _right.Children.Add(Kit.Cell(foot, 2, 0));
        }

        /// <summary>In a high window the rows of options get some air, instead of an empty part below them.</summary>
        static void Spread(Grid body, Size room)
        {
            var rows = new Dictionary<UniformGrid, int>(); Action<object> find = null; find = o => { var g = o as UniformGrid; if (g != null) { rows[g] = (g.Children.Count + g.Columns - 1) / g.Columns; return; } var d = o as DependencyObject; if (d != null) foreach (object x in LogicalTreeHelper.GetChildren(d)) if (!(x is Choice)) find(x); }; find(body);
            foreach (var g in rows.Keys) g.Height = double.NaN; body.MinHeight = 0; body.Measure(new Size(room.Width, double.PositiveInfinity)); double spare = room.Height - body.DesiredSize.Height, lines = 0;
            foreach (var part in body.Children.OfType<Border>().SelectMany(c => c.Child is StackPanel ? ((StackPanel)c.Child).Children.OfType<object>() : new object[] { c.Child })) { var mine = new HashSet<UniformGrid>(rows.Keys.Where(g => { DependencyObject at = g; while (at != null && at != part) at = LogicalTreeHelper.GetParent(at); return at != null; })); if (mine.Count > 0) lines += mine.Max(g => rows[g]); }
            double more = lines == 0 ? 0 : Math.Max(0, Math.Min(14, Math.Floor(spare / lines))); foreach (var g in rows) g.Key.Height = g.Value * (32 + more); body.MinHeight = room.Height;
        }

        /// <summary>Side by side, in these proportions.</summary>
        static Grid Row(double[] parts, params FrameworkElement[] all) { var g = new Grid(); for (int i = 0; i < all.Length; i++) { if (i > 0) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(parts[i], GridUnitType.Star) }); g.Children.Add(Kit.Cell(all[i], 0, i * 2)); } return g; }

        static TextBlock Label(string s) { var t = Kit.Gray(s, 12); t.Margin = new Thickness(2, 0, 0, 5); return t; }

        /// <summary>Every option in sight, one click away.</summary>
        static StackPanel Options(string label, IEnumerable<string[]> list, string now, int columns, Action<string> set) { var o = Kit.Pills("profile " + label, list, now, set, columns); o.Tag = label; return new StackPanel { Children = { Label(label), o } }; }

        static readonly int[] Quick = { 0xFFFFFF, 0xFF2010, 0xFF8000, 0xFFD000, 0x20E040, 0x00E5FF, 0x2060FF, 0x8000FF, 0xFF20A0 };

        /// <summary>The halo or the alienhead: what it does, and below it the color, the speed or a word about it.</summary>
        FrameworkElement Rear(string label, string word, bool small, Action<string> set)
        {
            var l = RearLight.Read(word) ?? new RearLight(); string mode = RearLight.Read(word) == null ? "" : l.Mode; var hint = Kit.Gray("", 12); hint.Margin = new Thickness(2, 1, 0, 0);
            var dots = new StackPanel { Orientation = Orientation.Horizontal, Height = 26 }; var speed = new Slider { Minimum = 1, Maximum = 100, Value = l.Speed, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center }; System.Windows.Automation.AutomationProperties.SetName(speed, label + " speed"); var name = Kit.Gray("Speed", 12); name.VerticalAlignment = VerticalAlignment.Center; var pace = new DockPanel { Height = 24, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 12, 8), Children = { Kit.At(name, Dock.Left, 2, 0, 8), speed } };
            Border any = Dot(l.Color); any.ToolTip = Ui.T("More Colors"); Action write = () => Soon(() => set(mode == "" ? "" : l.Word));
            Action mark = () => { foreach (Border b in dots.Children) b.BorderBrush = Draw.B(b == any ? Quick.Contains(l.Color) ? 0x4A4E57 : 0xF1F2F4 : (int)b.Tag == l.Color ? 0xF1F2F4 : 0x4A4E57); any.Background = Draw.B(l.Color); };
            foreach (int c in small ? Quick.Where(x => x != 0xFF8000 && x != 0x2060FF && x != 0xFFD000) : Quick) /* fewer in a narrow window */ { int at = c; var b = Dot(c); b.Tag = c; b.MouseLeftButtonUp += (s, e) => { l.Color = at; mark(); write(); }; dots.Children.Add(b); }
            any.MouseLeftButtonUp += (s, e) => { if (_app.Picker != null) _app.Picker.Open(any, l.Color, c => { l.Color = c; mark(); write(); }, null); }; dots.Children.Add(any); mark(); speed.ValueChanged += (s, e) => { l.Speed = (int)speed.Value; write(); };
            Action show = () =>
            {
                Func<bool, Visibility> v = on => on ? Visibility.Visible : Visibility.Collapsed; bool color = mode == RearLight.Color_ || mode == RearLight.Breathing, moves = mode == RearLight.Cycle || mode == RearLight.Breathing; dots.Visibility = v(color); pace.Visibility = v(moves); hint.Visibility = v(!color);
                hint.Text = Ui.T(mode == "" ? "Stays as you set it yourself." : mode == RearLight.Off ? "Dark while this profile is on." : mode == RearLight.Heat ? "Blue when cool, red when very hot." : mode == RearLight.Cycle ? "Goes through every color." : "Follows the keys next to it.");
            };
            var modes = Kit.Pills("profile " + label, Same(RearLight.Modes), mode, v => { mode = v; if (v != "") l.Mode = v; show(); write(); Now(); }, small ? 2 : 3); modes.Tag = label; show();
            int columns = small ? 2 : 3; modes.VerticalAlignment = VerticalAlignment.Top; var rail = new Grid { Children = { modes, pace } }; rail.SizeChanged += (s, e) => pace.Width = Math.Max(40, (e.NewSize.Width - 6) * (columns - 1) / columns - 22); // in the free places after the last option
            return new StackPanel { Children = { Label(label), rail, new StackPanel { Height = small ? 32 : 26, Margin = new Thickness(0, 6, 0, 0), Children = { dots, hint } } } };
        }
        static Border Dot(int c) { return new Border { Width = 21, Height = 21, CornerRadius = new CornerRadius(10.5), Margin = new Thickness(1, 0, 3.5, 0), Background = Draw.B(c), BorderThickness = new Thickness(2), Cursor = System.Windows.Input.Cursors.Hand }; }

        /// <summary>A slider or a color that is being dragged is saved when it rests for a moment.</summary>
        void Soon(Action a) { _later = a; _soon.Stop(); _soon.Start(); }
        void Now() { _soon.Stop(); var a = _later; _later = null; if (a != null) a(); }

        // ---------- automatic ----------

        void Automatic()
        {
            _title = Kit.H("Automatic", 15); _state = Kit.Gray("", 12.5); _state.TextTrimming = TextTrimming.CharacterEllipsis; _state.MaxHeight = 36; _turn = Kit.Flat("Turn On", () => { _app.Use(""); Mark(); }); _turn.SetResourceReference(Control.BackgroundProperty, "AccentSoft"); _turn.MinWidth = 86;
            _right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); _right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 190 }); _right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _right.Children.Add(Head(new DockPanel { Children = { Kit.At(Glyph("", 34), Dock.Left, 0, 0, 12), Kit.At(_turn, Dock.Right, 10), new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _state } } } }));
            var mine = _app.Mine(); var g = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, -8, 0) }; var halo = RearLight.Read(mine.Halo); var head = RearLight.Read(mine.Head);
            Action<string, string, string, int> tile = (label, value, page, color) =>
            {
                var v = Kit.H(value, 15); v.TextTrimming = TextTrimming.CharacterEllipsis; FrameworkElement line = v; if (color >= 0) line = new DockPanel { Children = { Kit.At(new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Background = Draw.B(color), VerticalAlignment = VerticalAlignment.Center }, Dock.Left, 0, 1, 7), v } };
                var c = Kit.Style(new Button { Margin = new Thickness(0, 0, 8, 8), Content = new StackPanel { Children = { Kit.Gray(label, 12), line } } }, "Flat"); c.SizeChanged += (s, e) => ((FrameworkElement)c.Content).Width = Math.Max(20, c.ActualWidth - 30); c.ToolTip = Ui.T("Click to change it."); c.Click += (s, e) => _app.Go(page); System.Windows.Automation.AutomationProperties.SetName(c, label + ": " + value); g.Children.Add(c);
            };
            Func<RearLight, string> look = l => l == null ? "Not Available" : RearLight.Modes.First(m => m[0] == l.Mode)[1]; Func<RearLight, int> dot = l => l != null && (l.Mode == RearLight.Color_ || l.Mode == RearLight.Breathing) ? l.Color : -1;
            tile("Fans", FanName(mine.Fan), "Fans", -1); tile("Processor Boost", Ready.Boosts.Where(b => b[0] == mine.Boost).Select(b => b[1].Replace("Custom, From Power", "Custom")).FirstOrDefault() ?? "Full", "Power", -1); tile("CPU Power", mine.Watts < 0 ? "No Limit" : mine.Watts + " W", "Power", -1); tile("Low Power", _app.Low() ? "On" : "Off", "Power", -1);
            tile("Keyboard", LightName(mine.Light), "Lights", -1); tile("Live Info on Keys", Ready.Live.First(l => l[0] == mine.Live)[1], "Lights", -1); tile("Halo", look(halo), "Rear", dot(halo)); tile("Alienhead", look(head), "Rear", dot(head));
            var card = Kit.Card(new DockPanel { Children = { Kit.At(new StackPanel { Children = { Kit.H("Your Own Setup"), Kit.Gray("What the laptop uses while no profile is on. Click one to change it.") } }, Dock.Top, 0, 0, 0, 10), g } }, 0, 0, 0, 10); card.Padding = new Thickness(16, 12, 16, 6); _right.Children.Add(Kit.Cell(card, 1, 0));

            _programs = new StackPanel(); var follow = Kit.Switch("Follow Programs", _set.ProfilesOn, on => { _set.ProfilesOn = on; _app.Changed(); Programs(); Mark(); }); var add = Kit.Flat("Add Program", null); add.Click += (s, e) => Offer(add, null);
            var list = Kit.Card(new DockPanel { Children = { Kit.At(new DockPanel { Children = { Kit.At(add, Dock.Right, 14), Kit.At(follow, Dock.Right), new StackPanel { Children = { Kit.H("Programs"), Kit.Gray("A program starts its profile when it opens, and everything goes back when you close it.") } } } }, Dock.Top, 0, 0, 0, 10), Kit.Scroll(_programs) } }); list.Padding = new Thickness(16, 12, 16, 8); _right.SizeChanged -= Lower; _right.SizeChanged += Lower; _low = list; Lower(null, null); _right.Children.Add(Kit.Cell(list, 2, 0));
        }

        Border _low;
        /// <summary>The programs scroll before they push the rest out of the window.</summary>
        void Lower(object s, SizeChangedEventArgs e) { if (_low != null) _low.MaxHeight = Math.Max(170, _right.ActualHeight - 275); }

        /// <summary>The drop-downs for a program with its own mix.</summary>
        UniformGrid Picks(AppProfile p, int columns, Action done)
        {
            var g = new UniformGrid { Columns = columns, Margin = new Thickness(0, 0, -10, 0) }; Action<string, IEnumerable<string[]>, string, int, Action<string>> one = (label, list, now, wide, set) => g.Children.Add(Pick(label, list, now, wide, v => { set(v); done(); }));
            Func<string, string> mode = w => { var l = RearLight.Read(w); return l == null ? "" : l.Mode; }; Func<string, string, string> to = (w, m) => { var l = RearLight.Read(w) ?? new RearLight(); l.Mode = m; return m == "" ? "" : l.Word; };
            one("Fans", Same(_app.Fans), p.Fan, 2, v => p.Fan = v); one("Processor Boost", Ready.Boosts, p.Boost, 2, v => p.Boost = v); one("CPU Power", Ready.Watts, p.Watts.ToString(), 3, v => p.Watts = int.Parse(v)); one("Keyboard", Same(_app.Lights), p.Light, 4, v => p.Light = v); one("Live Info on Keys", Ready.Live, p.Live, 1, v => p.Live = v);
            if (_app.Rear()) { one("Halo", Same(RearLight.Modes), mode(p.Halo), 2, v => p.Halo = to(p.Halo, v)); one("Alienhead", Same(RearLight.Modes), mode(p.Head), 2, v => p.Head = to(p.Head, v)); }
            return g;
        }
        static StackPanel Pick(string label, IEnumerable<string[]> list, string now, int columns, Action<string> set) { return new StackPanel { Margin = new Thickness(0, 0, 10, 0), Children = { Kit.Gray(label, 12), new Choice(list.ToList(), now, columns, set) { Margin = new Thickness(0, 4, 0, 0) } } }; }
        static IEnumerable<string[]> Same(IEnumerable<string[]> list) { return new[] { new[] { "", "No Change" } }.Concat(list); }
        public string Describe(AppProfile p) { return Ui.T(Ready.Describe(p, FanName, LightName)); }
        string FanName(string id) { var f = _app.Fans.FirstOrDefault(x => x[0] == id); return f == null ? id.StartsWith("bios:") ? "Dell Mode" : id == "" ? "Not Set" : "Low Power" : f[1]; }
        string LightName(string id) { var f = _app.Lights.FirstOrDefault(x => x[0] == id); return f == null ? "Not Set" : f[1]; }

        // ---------- what is on ----------

        /// <summary>The page was opened.</summary>
        public void Open() { Shape(); Look(); }

        async void Look()
        {
            if (_looking) return; _looking = true;
            try { _seen = await Task.Run(() => _apps.Windows()); } catch (Exception) { _seen = new List<OpenApp>(); }
            _looking = false; foreach (var a in _seen) if (a.Icon != null) _icons[a.Exe] = a.Icon; Programs();
        }

        /// <summary>Something about the profiles changed elsewhere, such as a restored backup or a test.</summary>
        public void Draw_() { if (_list.Children.Count != _set.Made.Count + 7) List(); Shape(); }

        /// <summary>Which one is active changed: only the labels move.</summary>
        public void Mark()
        {
            if (_set.Using != _usedLast) { _usedLast = _set.Using; if (_usedLast != "" && _usedLast != _shown) { Leave(); _shown = _usedLast; Shape(); return; } } // the one just switched on is the one to look at
            var now = _app.Now(); var does = Ready.Does(_set, now); string on = now == null ? "" : _set.Using != "" ? _set.Using : does != null && does.Id != null ? does.Id : null; // null = a program with its own mix
            foreach (var r in _rows)
            {
                bool auto = r.Key == ""; var p = auto ? null : Ready.Find(_set, r.Key); if (!auto && p == null) continue; r.Value.IsChecked = r.Key == _shown; _on[r.Key].IsChecked = r.Key == _set.Using; string k = auto ? "" : _app.Keys(r.Key); _keys[r.Key].Text = k; _keys[r.Key].Visibility = k == "" ? Visibility.Collapsed : Visibility.Visible;
                _names[r.Key].Foreground = Draw.B(r.Key == _set.Using || r.Key == on && !auto ? Kit.Text : 0xA6ABB5); if (auto) { _does[""].Text = Ui.T(_set.Using != "" || now == null ? "Your setup, or an open program's" : "Now it follows " + now.Name); continue; }
                _names[r.Key].Text = p.Name; _does[r.Key].Text = Describe(p); System.Windows.Automation.AutomationProperties.SetName(r.Value, p.Name); System.Windows.Automation.AutomationProperties.SetName(_on[r.Key], p.Name + " on");
            }
            if (_state == null) return; bool mine = _set.Using == _shown; if (_programs != null) foreach (FrameworkElement c in _programs.Children) { var t = c.Tag as KeyValuePair<AppProfile, TextBlock>?; if (t != null) Say(t.Value.Key, t.Value.Value); }
            if (_shown == "") { _state.Text = Ui.T(mine ? now == null ? "On. No program asks for a profile, so your own setup counts." : "On. Now it follows " + now.Name + "." : "Off, because you switched on " + Ready.Find(_set, _set.Using).Name + " yourself."); _turn.Content = Ui.T(mine ? "On" : "Turn On"); _turn.IsEnabled = !mine; _turn.Opacity = mine ? 0.45 : 1; return; }
            var shown = Ready.Find(_set, _shown); _turn.Content = Ui.T(mine ? "Turn Off" : "Turn On"); string keys = _app.Keys(_shown); _key.Content = Ui.T(_asks != null ? "Press…" : keys == "" ? "Set a Key" : keys);
            _reset.Visibility = _turn.Visibility = _asks != null ? Visibility.Collapsed : Visibility.Visible; _state.Visibility = _asks == null && _wide != 0 && _wide < 640 ? Visibility.Collapsed : Visibility.Visible;
            _state.Text = Ui.T(_asks ?? (mine ? "On. Changes count at once." : on == _shown ? now == shown ? "On by itself. Changes count at once." : "On because " + now.Name + " is open." : "Off. You can change it before you switch it on."));
            if (Ready.IsOwn(_shown)) { _reset.Content = Ui.T(_sure ? "Really Delete?" : "Delete"); return; }
            bool can = _before != null || Ready.Changed(shown); _reset.Content = Ui.T(_before == null ? "Reset" : "Undo Reset"); _reset.IsEnabled = can; _reset.Opacity = can ? 1 : 0.45; _reset.ToolTip = Ui.T(_before == null ? "Gives this profile back its original name and setup." : "Brings back the name and setup you had.");
        }

        void Say(AppProfile p, TextBlock t)
        {
            bool now = _app.Now() == p; t.Text = Ui.T(now ? "Active Now" : p.Empty ? "Pick what changes" : _set.Using != "" ? "Waits for Automatic" : ""); if (now) t.SetResourceReference(TextBlock.ForegroundProperty, "Accent"); else t.Foreground = Draw.B(Kit.Soft);
        }

        // ---------- programs ----------

        /// <summary>The list in Automatic, or the row below a profile.</summary>
        void Programs()
        {
            if (_starts != null)
            {
                _starts.Children.Clear(); foreach (var p in _set.Profiles.Where(x => x.Use == _shown)) { var q = p; var off = Kit.Style(new Button { Content = "✕", FontSize = 11, VerticalAlignment = VerticalAlignment.Center, ToolTip = Ui.T("It no longer starts this profile.") }, "Link"); System.Windows.Automation.AutomationProperties.SetName(off, "Remove " + p.Name); off.Click += (s, e) => { _set.Profiles.Remove(q); Programs(); _app.Changed(); }; var name = Kit.Line(p.Name); name.Margin = new Thickness(8, 0, 4, 0); _starts.Children.Add(new Border { Background = Draw.B(0x24272C), CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 3, 2, 3), Margin = new Thickness(0, 0, 8, 0), Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { Kit.Badge(p.Name, Icon(p), 26), name, off } } }); }
                if (_starts.Children.Count == 0) _starts.Children.Add(Kit.Line(_wide < 640 ? "Nothing yet." : "Nothing yet. Add a program, and it switches this profile on when it opens.", Kit.Soft)); else if (!_set.ProfilesOn) _starts.Children.Add(Kit.Line("Follow Programs is off in Automatic.", Kit.Warn)); return;
            }
            if (_programs == null) return; _programs.Children.Clear(); foreach (var p in _set.Profiles) { var row = Row(p); row.Opacity = _set.ProfilesOn ? 1 : 0.5; _programs.Children.Add(row); }
            var open = _seen.Where(x => !_set.Profiles.Any(p => Is(p, x.Exe))).ToList(); if (open.Count == 0) { if (_set.Profiles.Count == 0) _programs.Children.Add(Kit.At(Kit.Gray("Looking for open programs…"), Dock.Top, 0, 0, 0, 8)); return; }
            var grid = new UniformGrid { Columns = _wide < 640 ? 2 : 3, Margin = new Thickness(0, _set.Profiles.Count == 0 ? 0 : 4, -8, 0) }; if (_set.Profiles.Count > 0) _programs.Children.Add(Kit.At(Kit.Gray("Open Now", 12), Dock.Top, 2, 2));
            foreach (var a in open) { var app = a; var name = Kit.Line(a.Name); name.Margin = new Thickness(12, 0, 10, 0); name.ToolTip = a.Exe + ".exe"; var box = Kit.Box(new DockPanel { Children = { Kit.Badge(a.Name, a.Icon, 30), Kit.At(Kit.Flat("Add", () => Add(app, null)), Dock.Right), name } }); box.Margin = new Thickness(0, 0, 8, 8); grid.Children.Add(box); }
            _programs.Children.Add(grid);
        }

        ImageSource Icon(AppProfile p) { ImageSource icon; if (!_icons.TryGetValue(p.Exe, out icon)) _icons[p.Exe] = icon = WindowsApps.IconOf(p.File_); return icon; }

        /// <summary>A small list of the open programs, to add one. "to" = the profile it starts.</summary>
        void Offer(Button from, string to)
        {
            Look(); var list = new StackPanel { MinWidth = 220 }; var box = Kit.Style(new Border { Child = new ScrollViewer { Content = list, MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false } }, "PopupBox"); box.Padding = new Thickness(6); var popup = new Popup { PlacementTarget = from, Placement = PlacementMode.Top, VerticalOffset = -6, StaysOpen = false, AllowsTransparency = true, Child = box };
            foreach (var a in _seen.Where(x => !_set.Profiles.Any(p => Is(p, x.Exe) && (to == null || p.Use == to)))) { var app = a; var name = Kit.Line(a.Name); name.Margin = new Thickness(10, 0, 0, 0); var b = Kit.Style(new Button { Margin = new Thickness(0, 0, 0, 4), Content = new StackPanel { Orientation = Orientation.Horizontal, Width = 200, Children = { Kit.Badge(a.Name, a.Icon, 26), name } } }, "Flat"); b.Click += (s, e) => { popup.IsOpen = false; Add(app, to); }; list.Children.Add(b); }
            list.Children.Add(Kit.Flat("Choose a File", () => { popup.IsOpen = false; Browse(to); })); popup.IsOpen = true; Motion.Enter(box, 0, 6);
        }

        static bool Is(AppProfile p, string exe) { return string.Equals(p.Exe, exe, StringComparison.OrdinalIgnoreCase); }

        /// <summary>The profile that suits a program, by its folder or its name.</summary>
        static string Guess(OpenApp a)
        {
            string t = (a.File_ + " " + a.Exe).ToLowerInvariant();
            if (new[] { "steamapps", "epic games", "riot games", "ubisoft", "\\games\\", "gog galaxy" }.Any(t.Contains)) return "games";
            return new[] { "chrome", "msedge", "firefox", "brave", "teams", "zoom", "winword", "powerpnt", "excel" }.Contains(a.Exe.ToLowerInvariant()) ? "browse" : Ready.Mine;
        }

        void Add(OpenApp a, string to)
        {
            var p = _set.Profiles.FirstOrDefault(x => Is(x, a.Exe)); if (p == null) _set.Profiles.Add(p = new AppProfile { Exe = a.Exe, Name = a.Name, File_ = a.File_, Use = to ?? Guess(a) }); else if (to != null) p.Use = to;
            p.Clean(); if (a.Icon != null) _icons[a.Exe] = a.Icon; _set.ProfilesOn = true; if (_shown == "") Shape(); else Programs(); _app.Changed();
        }

        void Browse(string to)
        {
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Choose a Program", Filter = "Programs|*.exe", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) };
            if (d.ShowDialog(Window.GetWindow(_view)) == true) Add(WindowsApps.Describe(Path.GetFileNameWithoutExtension(d.FileName), d.FileName), to);
        }

        FrameworkElement Row(AppProfile p)
        {
            var state = new TextBlock { FontSize = 12, Margin = new Thickness(0, 1, 0, 0) }; Say(p, state);
            var when = Kit.Pills("when " + p.Exe, new[] { new[] { "", "Open", "While it is running, also in the background." }, new[] { "front", "In Front", "Only while its window is in front." } }, p.Front ? "front" : "", v => { p.Front = v != ""; _app.Changed(); }); when.Width = 150;
            var name = Kit.H(p.Name, 14); name.TextTrimming = TextTrimming.CharacterEllipsis; name.ToolTip = p.Exe + ".exe"; var which = new Choice(new[] { new[] { "", "Own Mix" } }.Concat(Ready.Every(_set).Select(r => new[] { r.Id, r.Name })).ToList(), p.Use, 1, v => { if (v == "" && p.Use != "") p.Take(Ready.Find(_set, p.Use)); p.Use = v; Programs(); _app.Changed(); }) { Width = 170, VerticalAlignment = VerticalAlignment.Center };
            var top = new DockPanel { Children = { Kit.Badge(p.Name, Icon(p), 32), Kit.At(Kit.Flat("Remove", () => { _set.Profiles.Remove(p); Programs(); _app.Changed(); }), Dock.Right, 10), Kit.At(when, Dock.Right, 10), Kit.At(which, Dock.Right), new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 10, 0), Children = { name, state } } } }; var all = new StackPanel { Children = { top } };
            if (p.Use == "") { var g = Picks(p, 4, () => { Say(p, state); _app.Changed(); }); foreach (FrameworkElement e in g.Children) e.Margin = new Thickness(0, 0, 10, 8); g.Margin = new Thickness(0, 8, -10, -4); all.Children.Add(g); }
            var card = Kit.Box(all); card.Tag = new KeyValuePair<AppProfile, TextBlock>(p, state); return card;
        }
    }

    /// <summary>A drop-down in the look of the window: a button with the current option, and a small popup with all of them.</summary>
    public sealed class Choice : Grid
    {
        readonly TextBlock _text = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis }; readonly Popup _popup;
        /// <summary>As if it was picked from the list.</summary>
        public readonly Action<string> Choose; public string Now { get { return _text.Text; } }
        public Choice(List<string[]> options, string now, int columns, Action<string> pick)
        {
            Action<string> show = id => { var o = options.FirstOrDefault(x => x[0] == id) ?? options[0]; _text.Text = Ui.T(o[1]); _text.Foreground = Draw.B(o[0] == "" ? 0x9A9FA9 : 0xF1F2F4); }; show(now); Choose = id => { show(id); pick(id); };
            var arrow = new TextBlock { Text = "\xE70D", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, Foreground = Draw.B(0x9A9FA9), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) }; DockPanel.SetDock(arrow, Dock.Right);
            var line = new DockPanel { Children = { arrow, _text } }; var b = new Button { Content = line }; b.SetResourceReference(FrameworkElement.StyleProperty, "Flat");
            b.SizeChanged += (s, e) => line.Width = Math.Max(20, b.ActualWidth - 27); // the style centers its content, and the arrow belongs at the end
            var list = new UniformGrid { Columns = columns }; var box = new Border { Child = list, Padding = new Thickness(6) }; box.SetResourceReference(FrameworkElement.StyleProperty, "PopupBox"); box.Padding = new Thickness(6);
            _popup = new Popup { PlacementTarget = b, Placement = PlacementMode.Bottom, VerticalOffset = 6, StaysOpen = false, AllowsTransparency = true, Child = box };
            string group = "choice" + GetHashCode();
            foreach (var o in options)
            {
                string id = o[0]; var r = new RadioButton { Content = Ui.T(o[1]), GroupName = group, IsChecked = id == now, MinWidth = columns == 1 ? 150 : 108, Tag = id }; r.SetResourceReference(FrameworkElement.StyleProperty, "Seg");
                r.Click += (s, e) => { _popup.IsOpen = false; Choose(id); }; list.Children.Add(r);
            }
            b.Click += (s, e) => { _popup.IsOpen = true; Motion.Enter(box, 0, 6); };
            Children.Add(b); Children.Add(_popup);
        }
    }
}
