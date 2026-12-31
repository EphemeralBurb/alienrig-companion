using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace M15Control
{
    sealed class TourStep
    {
        /// <summary>"Page", or "Page/tab" for a page with tabs.</summary>
        public string Page, Title, Text;
        /// <summary>What it is about. Null = nothing in particular.</summary>
        public Func<FrameworkElement> At;
    }

    sealed class TourPart { public string Name; public List<TourStep> Steps = new List<TourStep>(); }

    /// <summary>The tutorial: it opens each page, leaves only one part of it lit and explains that part. Any part can be left out before it starts, or skipped on the way.</summary>
    sealed class Tour : Grid
    {
        readonly List<TourPart> _all; readonly Action<string> _go; readonly Action _seen; readonly HashSet<string> _want;
        readonly RectangleGeometry _whole = new RectangleGeometry(), _hole = new RectangleGeometry { RadiusX = 18, RadiusY = 18 }; readonly Border _ring, _card; readonly Canvas _space = new Canvas();
        readonly System.Windows.Threading.DispatcherTimer _follow = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) }; int _ticks;
        List<TourPart> _parts = new List<TourPart>(); int _part, _step; Rect _lit; string _from = "Home"; Func<string> _page;

        public bool Open { get { return Visibility == Visibility.Visible; } }
        /// <summary>The step on screen, null in the first and the last card.</summary>
        public TourStep Now { get { return Open && _part >= 0 && _part < _parts.Count ? _parts[_part].Steps[_step] : null; } }
        public string Part { get { return Now == null ? "" : _parts[_part].Name; } }
        public Rect Lit { get { return _lit; } } public Rect Card { get { return new Rect(Canvas.GetLeft(_card), Canvas.GetTop(_card), _card.ActualWidth, _card.ActualHeight); } }
        public IEnumerable<TourPart> Parts { get { return _all; } }

        /// <summary>"go" opens a page, "page" says which one is open, and "seen" is called when the user finishes or skips it.</summary>
        public Tour(List<TourPart> parts, Action<string> go, Func<string> page, Action seen)
        {
            _all = parts; _go = go; _page = page; _seen = seen; _want = new HashSet<string>(parts.Select(p => p.Name)); Visibility = Visibility.Collapsed; Panel.SetZIndex(this, 50); Focusable = false;
            Children.Add(new System.Windows.Shapes.Path { Fill = Draw.B(0x08090B, 0.8), Data = new CombinedGeometry(GeometryCombineMode.Exclude, _whole, _hole) });
            _ring = new Border { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(2), Background = Brushes.Transparent }; _ring.SetResourceReference(Border.BorderBrushProperty, "Accent"); // it also keeps clicks away from what is lit
            _card = new Border { Width = 400, Background = Draw.B(0x1E2025), BorderBrush = Draw.B(0x3A3E46), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(22, 18, 22, 18) };
            KeyboardNavigation.SetTabNavigation(_card, KeyboardNavigationMode.Cycle); KeyboardNavigation.SetControlTabNavigation(_card, KeyboardNavigationMode.Cycle);
            _space.Children.Add(_ring); _space.Children.Add(_card); Children.Add(_space); SizeChanged += (s, e) => Place(); _card.SizeChanged += (s, e) => Place();
            _follow.Tick += (s, e) => { if (++_ticks == 20) _follow.Interval = TimeSpan.FromMilliseconds(250); Place(); };
            PreviewKeyDown += (s, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Escape) Leave(); else if (Now != null && e.Key == System.Windows.Input.Key.Right) Next(); else if (Now != null && e.Key == System.Windows.Input.Key.Left) Back(); else return;
                e.Handled = true;
            };
        }

        // ---------- moving through it ----------

        /// <summary>The first card, where the parts are picked.</summary>
        public void Welcome()
        {
            _from = _page(); _part = -1; _step = 0; Visibility = Visibility.Visible; _want.Clear(); foreach (var p in _all) _want.Add(p.Name);
            var parts = new UniformGrid { Columns = 3, Margin = new Thickness(0, 14, -8, 0) }; Button start = Strong("Start", Start);
            foreach (var p in _all)
            {
                string name = p.Name; var t = Kit.Style(new ToggleButton { Content = Ui.T(name), IsChecked = true, Margin = new Thickness(0, 0, 8, 8) }, "Flat");
                t.Click += (s, e) => { if (t.IsChecked == true) _want.Add(name); else _want.Remove(name); start.IsEnabled = _want.Count > 0; start.Opacity = _want.Count > 0 ? 1 : 0.45; }; parts.Children.Add(t);
            }
            Fill(500, new StackPanel { Children = { Kit.H("Welcome to " + AppInfo.Name, 21), Body("A short tour of each page. Click a part to leave it out, or skip it later on the way."), parts, Row(Kit.Flat("Skip Tutorial", Leave), start) } }, start);
        }

        public void Start() { _parts = _all.Where(p => _want.Contains(p.Name)).ToList(); if (_parts.Count == 0) { Leave(); return; } _part = _step = 0; Show(); }
        public void Next() { if (_step + 1 < _parts[_part].Steps.Count) _step++; else { _part++; _step = 0; } if (_part < _parts.Count) Show(); else Finish(); }
        public void Skip() { _part++; _step = 0; if (_part < _parts.Count) Show(); else Finish(); }
        public void Back() { if (_step > 0) _step--; else if (_part > 0) { _part--; _step = _parts[_part].Steps.Count - 1; } else return; Show(); }

        void Finish()
        {
            _part = _parts.Count; _go(_from); var done = Strong("Done", Leave);
            Fill(400, new StackPanel { Children = { Kit.H("That Is All", 21), Body("You can open this tutorial again from the Settings page."), Row(null, done) } }, done); Sounds.Play(Sounds.Done);
        }

        public void Leave() { if (!Open) return; _follow.Stop(); Visibility = Visibility.Collapsed; _seen(); }

        // ---------- drawing ----------

        void Show()
        {
            var s = Now; var part = _parts[_part]; _go(s.Page);
            var bars = new UniformGrid { Rows = 1, Margin = new Thickness(0, 0, -4, 14), Height = 4 };
            for (int i = 0; i < _parts.Count; i++)
            {
                double full = i < _part ? 1 : i > _part ? 0 : (_step + 1.0) / part.Steps.Count; var g = new Grid { Margin = new Thickness(0, 0, 4, 0) }; g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(full, GridUnitType.Star) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - full, GridUnitType.Star) });
                var back = new Border { Background = Draw.B(0x3A3E46), CornerRadius = new CornerRadius(2) }; Grid.SetColumnSpan(back, 2); var on = new Border { CornerRadius = new CornerRadius(2) }; on.SetResourceReference(Border.BackgroundProperty, "Accent"); g.Children.Add(back); g.Children.Add(on); bars.Children.Add(g);
            }
            bool last = _part == _parts.Count - 1 && _step == part.Steps.Count - 1; var next = Strong(last ? "Finish" : "Next", Next); var back_ = Kit.Flat("Back", Back); back_.Visibility = _part + _step == 0 ? Visibility.Collapsed : Visibility.Visible;
            var end = Kit.Flat("End", Leave); end.ToolTip = Ui.T("Closes the tutorial."); var skip = Kit.Flat("Skip This Part", Skip); skip.Visibility = _part == _parts.Count - 1 ? Visibility.Collapsed : Visibility.Visible; skip.Margin = new Thickness(0, 0, 8, 0);
            var head = new DockPanel { Margin = new Thickness(0, 0, -8, 2), Children = { Kit.At(end, Dock.Right), Kit.Line(part.Name + "  ·  " + (_step + 1) + " of " + part.Steps.Count, Kit.Soft) } };
            var title = Kit.H(s.Title, 18); title.TextWrapping = TextWrapping.Wrap;
            Fill(400, new StackPanel { Children = { bars, head, title, Body(s.Text), Row(back_, skip, next) } }, next);
        }

        static TextBlock Body(string s) { var t = Kit.Gray(s, 13.5); t.LineHeight = 20; t.Margin = new Thickness(0, 7, 0, 0); return t; }
        static Button Strong(string text, Action click) { var b = Kit.Flat(text, click); b.SetResourceReference(Control.ForegroundProperty, "Accent"); b.FontWeight = FontWeights.SemiBold; b.MinWidth = 76; return b; }
        /// <summary>The first button on the left and the rest on the right.</summary>
        static FrameworkElement Row(Button left, params Button[] right)
        {
            var d = new DockPanel { Margin = new Thickness(0, 18, 0, 0), LastChildFill = false }; foreach (var b in right.Reverse()) d.Children.Add(Kit.At(b, Dock.Right, b.Margin.Left, 0, b.Margin.Right)); if (left != null) d.Children.Add(Kit.At(left, Dock.Left)); return d;
        }

        void Fill(double width, UIElement content, Button first)
        {
            _card.Width = width; _card.Child = content; UpdateLayout(); Place(); Motion.Enter(_card, 0, 10, 220); first.Focus(); _ticks = 0; _follow.Interval = TimeSpan.FromMilliseconds(30); _follow.Start();
        }

        /// <summary>The light follows its part of the page, which moves while the page opens and when the window changes size.</summary>
        void Place()
        {
            if (!Open || ActualWidth == 0) return; _whole.Rect = new Rect(0, 0, ActualWidth, ActualHeight); var r = Rect.Empty; var s = Now; var e = s == null || s.At == null ? null : s.At();
            if (e != null && e.IsVisible && e.ActualWidth > 0) { try { r = e.TransformToVisual(this).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight)); r.Inflate(6, 6); r.Intersect(new Rect(3, 3, Math.Max(0, ActualWidth - 6), Math.Max(0, ActualHeight - 6))); } catch (InvalidOperationException) { r = Rect.Empty; } }
            _lit = r; _hole.Rect = r; _ring.Visibility = r.IsEmpty ? Visibility.Collapsed : Visibility.Visible; if (!r.IsEmpty) { Canvas.SetLeft(_ring, r.X); Canvas.SetTop(_ring, r.Y); _ring.Width = r.Width; _ring.Height = r.Height; }
            var at = Spot(new Size(ActualWidth, ActualHeight), r, new Size(_card.ActualWidth, _card.ActualHeight)); Canvas.SetLeft(_card, at.X); Canvas.SetTop(_card, at.Y);
        }

        /// <summary>Next to what is lit, on the side with the most room. If it fits nowhere, on the edge where it covers the least of it.</summary>
        public static Point Spot(Size all, Rect lit, Size card)
        {
            const double edge = 14, gap = 14; Func<double, double, double, double> keep = (v, size, most) => Math.Max(edge, Math.Min(v, most - size - edge));
            if (lit.IsEmpty) return new Point(Math.Max(0, (all.Width - card.Width) / 2), Math.Max(0, (all.Height - card.Height) / 2));
            double y = keep(lit.Y + (lit.Height - card.Height) / 2, card.Height, all.Height), x = keep(lit.X + (lit.Width - card.Width) / 2, card.Width, all.Width);
            var spots = new[] { new { Room = all.Width - lit.Right - gap - edge - card.Width, At = new Point(lit.Right + gap, y) }, new { Room = lit.X - gap - edge - card.Width, At = new Point(lit.X - gap - card.Width, y) },
                new { Room = all.Height - lit.Bottom - gap - edge - card.Height, At = new Point(x, lit.Bottom + gap) }, new { Room = lit.Y - gap - edge - card.Height, At = new Point(x, lit.Y - gap - card.Height) } };
            var best = spots.OrderByDescending(s => s.Room).First(); if (best.Room >= 0) return best.At;
            double right = all.Width - card.Width - edge, low = all.Height - card.Height - edge; Func<Point, double> covers = p => { var both = Rect.Intersect(new Rect(p, card), lit); return both.IsEmpty ? 0 : both.Width * both.Height; };
            return new[] { new Point(right, y), new Point(edge, y), new Point(x, low), new Point(x, edge), new Point(right, low) }.OrderBy(covers).First();
        }
    }

    public sealed partial class MainApp
    {
        Tour _tour;

        /// <summary>The card that a control is in.</summary>
        static FrameworkElement CardOf(FrameworkElement e)
        {
            for (DependencyObject d = e; d != null; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d)) { var b = d as Border; if (b != null && b.CornerRadius.TopLeft == 16) return b; }
            return e;
        }
        static FrameworkElement Up(FrameworkElement e) { return VisualTreeHelper.GetParent(e) as FrameworkElement ?? e; }

        void TourUi()
        {
            Sounds.Level = _set.Sound; Sounds.Awake = () => _visible && !_loading; Sounds.Mute = _demo; Sounds.Listen();
            var level = Kit.Pills("sounds", Sounds.All, _set.Sound, v => { _set.Sound = Sounds.Level = v; Sounds.Play(Sounds.Pick); Save(); }); level.Background = Draw.B(0x17181C); level.Width = 168; System.Windows.Automation.AutomationProperties.SetName(level, "Sounds"); F<Border>("SoundHost").Child = level;
            F<TextBlock>("About").Text = Version + " by " + AppInfo.Author; F<TextBlock>("About").ToolTip = AppInfo.Name + " " + Version + "\n" + AppInfo.Copyright + ". MIT License.";
            var root = (Grid)_w.Content; _tour = new Tour(TourParts(), page => { int cut = page.IndexOf('/'); string name = cut < 0 ? page : page.Substring(0, cut); if (_page != name) Go(name); if (cut > 0 && name == "Power") PowerTab(page.EndsWith("/cell")); if (name == "Optimize") _trim.Tab(cut < 0 ? "Quick" : page.Substring(cut + 1)); }, () => _page, () => { if (_set.TourSeen) return; _set.TourSeen = true; Save(); });
            Grid.SetColumnSpan(_tour, 2); root.Children.Add(_tour); F<Button>("TourOpen").Click += (s, e) => _tour.Welcome();
        }

        static TourPart Part(string name, params TourStep[] steps) { return new TourPart { Name = name, Steps = steps.ToList() }; }
        static TourStep Step(string page, Func<FrameworkElement> at, string title, string text) { return new TourStep { Page = page, At = at, Title = title, Text = text }; }

        List<TourPart> TourParts()
        {
            Func<string, FrameworkElement> f = F<FrameworkElement>; Func<string, Func<FrameworkElement>> card = n => () => CardOf(f(n)), up = n => () => Up(f(n));
            var all = new List<TourPart>
            {
                Part("Overview",
                    Step("Home", up("NavHome"), "Every Page Is Here", "Pick a page on the left. Below, you always see your lights and your temperatures."),
                    Step("Home", () => Up(CardOf(f("HomeCpu"))), "Temperatures and Fans", "How hot the CPU and the GPU are, and how fast each fan is spinning now."),
                    Step("Home", card("HomeFans"), "Fan Mode in One Click", "Fan Curves are the modes of this app. Dell Modes are the ones that came with the laptop."),
                    Step("Home", () => Up(CardOf(f("HomeLow"))), "Low Power and Boost", "Low Power makes the laptop cooler and slower. Processor Boost sets how far the CPU may speed up."),
                    Step("Home", () => f("Quit"), "Closing Is Not Quitting", "The X only hides the window, and the app keeps working next to the clock. Quit stops it and gives the fans back to the BIOS.")),
                Part("Lighting",
                    Step("Lights", card("KeyHost"), "Your Keyboard, Live", "This is what the keys show right now. Choose Custom below to paint them one by one."),
                    Step("Lights", card("MovingPills"), "Pick a Style", "Reactive styles follow your typing, Animated ones move on their own, and Still ones do not move. Your key presses are never saved."),
                    Step("Lights", up("LiveSet"), "Live Info and Schedule", "Live Info shows the temperature or the battery on the keys. Schedule dims, changes or turns off the lights at the hours you choose.")),
                Part("Halo & Alienhead",
                    Step("Rear", card("RearHost"), "The Lights on the Back", "Click the halo or the alienhead to turn it on or off."),
                    Step("Rear", () => f("RearBody"), "A Style for Each One", "Each light can have its own color and style, or follow the keyboard."),
                    Step("Rear", () => f("ThemeCard"), "Themes", "One click changes the keys, the halo and the alienhead together. Undo brings back what you had.")),
                Part("Cooling",
                    Step("Fans", card("FanPills"), "Choose a Fan Mode", "Point at a mode to read what it does. Compare tries the Dell modes and tells you which ones make a difference."),
                    Step("Fans", () => Up(CardOf(f("CpuHost"))), "Draw Your Own Curve", "Drag the points to set how fast a fan spins at each temperature. Double-click adds a point, and right-click removes it."),
                    Step("Fans", () => f("FanTest"), "Find Top Speed", "Measures the real top speed of your fans. It is loud for up to 40 seconds, and then your fan mode comes back.")),
                Part("Power",
                    Step("Power/cpu", card("LowNow"), "Low Power", "Turn it on when you want silence or a longer battery. The two sliders set how far it slows down the CPU and the GPU."),
                    Step("Power/cpu", card("BoostPills"), "Processor Boost", "Less boost means less heat and less noise. Custom lets you set the top speed of each type of core."),
                    Step("Power/cpu", card("HoldOn"), "CPU Power Limit", "Keeps the CPU under the watts you choose. It checks every second, so short peaks still pass."),
                    Step("Power/cell", card("ChargeOn"), "Charge Limit", "Stops charging at the level you choose, which is easier on the battery. It needs a laptop whose BIOS allows it."),
                    Step("Power/cell", card("Hz60"), "On Battery", "These changes turn on when you unplug the charger, and turn off when it is back.")),
                Part("Profiles",
                    Step("Profiles", () => _profiles.Left, "Everything in One Switch", "A profile sets the fans, the limits and the lights together. Turn it on here or with its key."),
                    Step("Profiles", () => _profiles.Right, "Make It Yours", "Change anything in a profile, even in the ready-made ones. You can also pick programs that turn it on while they are open."),
                    Step("Profiles", () => _profiles.AddButton, "Add Another", "New Profile starts with the fans, limits and lights that you have now.")),
                Part("Activity",
                    Step("Activity", () => _activity.Top, "What Slows It Down", "One sentence says what is holding the laptop back at this moment."),
                    Step("Activity", () => _activity.List, "Programs That Use the Most", "Close asks a program to close, like its X does. What Windows needs has no button.")),
                Part("Optimize",
                    Step("Optimize/Quick", () => CardOf((FrameworkElement)_trim.View.FindName("Go")), "Optimize in One Click", "Turns off the services and startup apps in the list below. Nothing changes until you click it, and Undo brings it all back."),
                    Step("Optimize/Startup", () => Up((FrameworkElement)_trim.View.FindName("NavQuick")), "Or Choose One by One", "Startup Apps, Services and Windows explain each entry before you turn it off. Changes lists everything you did, with a way back."),
                    Step("Optimize/Disk", () => _trim.Disk.View, "Free Up Space", "See Files lists what would be deleted before you clean. Scan shows which folders are the biggest.")),
                Part("Settings",
                    Step("Settings", () => _settings.MiniCard, "Mini Monitor", "A small window with temperatures, fans and FPS that stays above your games."),
                    Step("Settings", () => _settings.KeysCard, "Shortcuts", "They work in any program. Click one and press the new keys to change it."),
                    Step("Settings", () => _settings.BackupCard, "Backup", "Saves all your settings in one file, for a new laptop or before you try things."),
                    Step("Settings", up("SoundHost"), "Sounds and Startup", "Change or turn off the sounds, open this tutorial again, or let the app start with Windows.")),
            };
            if (!_model.HasRear) all.RemoveAll(p => p.Name == "Halo & Alienhead"); return all;
        }
    }
}
