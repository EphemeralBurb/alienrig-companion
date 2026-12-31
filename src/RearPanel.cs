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
    /// <summary>The controls of the halo and the alienhead on their own page, and the guided step that finds out which light is which.</summary>
    public class RearPanel
    {
        readonly Panel _body;
        readonly Button _again;             // Find Lights Again, next to the drawing
        readonly Settings _set;
        readonly ColorPicker _picker;
        readonly RearShow _show;
        readonly Action _changed;   // apply and save
        int[] _found;               // while searching
        int _at, _wasMethod;
        bool _last;                 // also try the likely power button
        readonly Action<string> _log;
        readonly bool _zones;       // the keyboard has no light for each key, so its zones may be here too
        readonly bool _search;      // finding the lights one by one is only offered where the power button is known
        public bool Searching { get { return _found != null; } }

        public RearPanel(Panel body, Settings set, ColorPicker picker, RearShow show, Action changed, Action<string> log, bool search, bool zones, Button again)
        {
            _log = log; _search = search; _zones = zones; _again = again; _again.Click += (s, e) => Intro();
            _body = body; _set = set; _picker = picker; _show = show; _changed = changed;
        }

        /// <summary>The page was left. An unfinished search is dropped and the lights go back to normal.</summary>
        public void Leave() { if (_found == null) return; _found = null; _show.Method = _wasMethod; _changed(); Draw_(); }

        public void Draw_()
        {
            _body.Children.Clear(); _again.Visibility = Visibility.Collapsed;
            if (_set.RearZones == null) { if (_search) Intro(); else { Card(); Text("The rear lights of this laptop are not available yet, so the app leaves them alone."); } return; }
            bool halo = _set.RearZones.Any(r => r >= RearRole.Halo && r <= RearRole.HaloRight), head = _set.RearZones.Contains(RearRole.Head);
            if (!halo && !head) { Card(); Text(_set.RearZones.Any(RearRole.IsZone) ? "This laptop has no halo. The four parts of its keyboard follow the Lighting page." : "No halo or alienhead was found."); }
            else
            {
                var both = new UniformGrid { Columns = 1, Margin = new Thickness(0, 0, 0, -14) };
                if (halo) both.Children.Add(Controls_("Halo", _set.Halo));
                if (head) both.Children.Add(Controls_("Alienhead", _set.Head));
                _body.Children.Add(both);
            }
            _again.Visibility = _search ? Visibility.Visible : Visibility.Collapsed;
        }

        readonly Dictionary<RearLight, string> _before = new Dictionary<RearLight, string>();

        /// <summary>A click on the drawing: turns one light off, or back to what it was.</summary>
        public void Toggle(bool head)
        {
            if (Searching || _set.RearZones == null) return;
            var l = head ? _set.Head : _set.Halo; string was;
            if (l.Mode == RearLight.Off) l.Mode = _before.TryGetValue(l, out was) ? was : RearLight.Match; else { _before[l] = l.Mode; l.Mode = RearLight.Off; }
            Draw_(); _changed();
        }

        static readonly int[] Quick = { 0xFFFFFF, 0xFF2010, 0xFF8000, 0xFFD000, 0x20E040, 0x00E5FF, 0x2060FF, 0x8000FF, 0xFF20A0 };

        FrameworkElement Controls_(string name, RearLight l)
        {
            var box = new StackPanel();
            var card = new Border { Child = box, Margin = new Thickness(0, 0, 0, 14), Padding = new Thickness(20, 14, 20, 12) }; card.SetResourceReference(FrameworkElement.StyleProperty, "Panel");
            box.Children.Add(new TextBlock { Text = Ui.T(name), FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
            var modes = new UniformGrid { Columns = 3 };
            modes.SizeChanged += (s, e) => { int n = e.NewSize.Width < 500 ? 3 : 6; if (modes.Columns != n) modes.Columns = n; };

            var dots = new StackPanel { Orientation = Orientation.Horizontal, Height = 34 };
            Border any = Dot(l.Color); any.ToolTip = Ui.T("More Colors");
            Action mark = () => { foreach (Border b in dots.Children) b.BorderBrush = Draw.B(b == any ? Quick.Contains(l.Color) ? 0x4A4E57 : 0xF1F2F4 : (int)b.Tag == l.Color ? 0xF1F2F4 : 0x4A4E57); any.Background = Draw.B(l.Color); };
            foreach (int c in Quick) { int at = c; var b = Dot(c); b.Tag = c; b.MouseLeftButtonUp += (s, e) => { l.Color = at; mark(); _changed(); }; dots.Children.Add(b); }
            any.Margin = new Thickness(8, 0, 0, 0); any.MouseLeftButtonUp += (s, e) => _picker.Open(any, l.Color, c => { l.Color = c; mark(); _changed(); }, null);
            dots.Children.Add(any); mark();

            var pace = new StackPanel { Orientation = Orientation.Horizontal, Height = 34 };
            var speed = new Slider { Width = 170, Minimum = 1, Maximum = 100, Value = l.Speed, LargeChange = 10, VerticalAlignment = VerticalAlignment.Center };
            speed.ValueChanged += (s, e) => { l.Speed = (int)speed.Value; _changed(); };
            pace.Children.Add(new TextBlock { Text = Ui.T("Speed"), VerticalAlignment = VerticalAlignment.Center, Foreground = Draw.B(0x9A9FA9), Margin = new Thickness(0, 0, 10, 0) }); pace.Children.Add(speed);
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Draw.B(0x9A9FA9), Margin = new Thickness(0, 8, 0, 0) };
            Action show = () =>
            {
                Func<bool, Visibility> v = on => on ? Visibility.Visible : Visibility.Collapsed;
                dots.Visibility = v(l.Mode == RearLight.Color_ || l.Mode == RearLight.Breathing);
                pace.Visibility = v(l.Mode == RearLight.Cycle || l.Mode == RearLight.Breathing);
                hint.Visibility = v(l.Mode == RearLight.Match || l.Mode == RearLight.Off || l.Mode == RearLight.Heat);
                hint.Text = Ui.T(l.Mode == RearLight.Off ? "This light is off." : l.Mode == RearLight.Heat ? "Blue when the laptop is cool, green, yellow, and red when it is very hot." : "Follows the keys next to it.");
            };
            foreach (var m in new[] { new[] { RearLight.Match, "Match Keys" }, new[] { RearLight.Color_, "Color" }, new[] { RearLight.Breathing, "Breathing" }, new[] { RearLight.Cycle, "Color Cycle" }, new[] { RearLight.Heat, "Temperature" }, new[] { RearLight.Off, "Off" } })
            {
                string id = m[0];
                var r = new RadioButton { Content = Ui.T(m[1]), GroupName = "rear " + name, IsChecked = l.Mode == id, Tag = id };
                r.SetResourceReference(FrameworkElement.StyleProperty, "Seg");
                r.Click += (s, e) => { l.Mode = id; show(); foreach (FrameworkElement x in new FrameworkElement[] { dots, pace, hint }) Motion.Enter(x, 0, 6); _changed(); };
                modes.Children.Add(r);
            }
            var rail = new Border { Child = modes }; rail.SetResourceReference(FrameworkElement.StyleProperty, "Rail");
            var more = new StackPanel { Height = 72, Margin = new Thickness(0, 10, 0, 0) };
            more.Children.Add(dots); more.Children.Add(pace); more.Children.Add(hint); show();
            box.Children.Add(rail); box.Children.Add(more);
            return card;
        }

        static Border Dot(int c) { return new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 0, 6, 0), Background = Draw.B(c), BorderThickness = new Thickness(2), Cursor = Cursors.Hand }; }

        Panel _card;
        /// <summary>Starts over with one empty card, for the texts of the search.</summary>
        void Card()
        {
            _body.Children.Clear(); _again.Visibility = Visibility.Collapsed; _card = new StackPanel();
            var b = new Border { Child = _card, Padding = new Thickness(20, 18, 20, 18) }; b.SetResourceReference(FrameworkElement.StyleProperty, "Panel"); _body.Children.Add(b);
        }
        // ---------- which light is which ----------

        void Cancel() { if (_found != null) Leave(); else Draw_(); }

        void Intro()
        {
            Card();
            int n = RearRole.ToTry(_show.Count, new int[0]).Count;
            Text("Dell numbers these lights differently in every model, so the app needs your help once. It turns " + n + " lights pink, one at a time, and you say what lit up.");
            Text("One of them could be the power button. If so, the app leaves it alone from then on, but it may stay pink until you restart.");
            Buttons(Flat("Start", () => { _wasMethod = _show.Method; _show.Method = 0; _last = false; _found = new int[_show.Count]; _at = 0; Ask(); }), _set.RearZones == null ? null : Flat("Not Now", Cancel));
        }

        void Ask()
        {
            var all = RearRole.ToTry(_show.Count, _found);
            if (_last && !all.Contains(2)) all.Add(2);
            if (_at >= all.Count)
            {
                bool any = _found.Any(x => x != RearRole.Nothing), good = _found.Any(x => x >= RearRole.Halo && x <= RearRole.Head || RearRole.IsZone(x));
                if (!any && _show.Method == 0) { _show.Method = 1; _at = 0; Ask(); return; }
                if (!good && !_last && _show.Count > 2)
                {
                    Card();
                    Text((_zones ? "Nothing" : "No halo or alienhead") + " yet. One light was left out because it is probably the power button. Trying it may leave the power button pink until you restart.");
                    Buttons(Flat("Try It", () => { _last = true; _found[2] = RearRole.Nothing; if (!any) _show.Method = 0; _at = RearRole.ToTry(_show.Count, _found).Count(z => z != 2); Ask(); }), Flat("Stop", Cancel));
                    return;
                }
                if (!good) { Cancel(); return; }
                _set.RearMethod = _show.Method; _set.RearZones = _found; _found = null; _set.RearOn = true;
                _changed(); Draw_(); return;
            }
            byte zone = all[_at];
            _show.Test(zone, _found);
            int tested = _show.Method; System.Threading.Tasks.Task.Delay(700).ContinueWith(t => _log("rear light " + zone + ", " + _show.Trace));
            Card();
            Text((tested == 0 ? "" : "Second try, in another way. ") + "Light " + (_at + 1) + " of " + all.Count + " should be pink now. What lit up?");
            var grid = new UniformGrid { Columns = 3 };
            var names = new[] { "Whole Halo", "Left of Halo", "Right of Halo", "Alienhead", "Power Button", "Nothing" }.ToList(); var roles = new[] { RearRole.Halo, RearRole.HaloLeft, RearRole.HaloRight, RearRole.Head, RearRole.Power, RearRole.Nothing }.ToList();
            if (_zones) { names.InsertRange(0, new[] { "Keys, Left", "Keys, Middle Left", "Keys, Middle Right", "Keys, Right" }); roles.InsertRange(0, new[] { RearRole.Zone1, RearRole.Zone2, RearRole.Zone3, RearRole.Zone4 }); grid.Columns = 4; }
            foreach (var a in names.Zip(roles, (n, r) => new { n, r }))
            {
                int role = a.r;
                var b = Flat(a.n, () => { _log("rear light " + zone + " is " + role); _found[zone] = role; _at++; Ask(); }); b.Margin = new Thickness(0, 0, 8, 8);
                grid.Children.Add(b);
            }
            _card.Children.Add(grid);
        }

        void Text(string s) { _card.Children.Add(new TextBlock { Text = Ui.T(s), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) }); }
        void Buttons(params Button[] all) { var p = new StackPanel { Orientation = Orientation.Horizontal }; foreach (var b in all.Where(x => x != null)) { b.Margin = new Thickness(0, 0, 8, 0); p.Children.Add(b); } _card.Children.Add(p); }
        static Button Flat(string text, Action click) { var b = new Button { Content = Ui.T(text) }; b.SetResourceReference(FrameworkElement.StyleProperty, "Flat"); b.Click += (s, e) => click(); return b; }
    }
}