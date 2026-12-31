using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace M15Control
{
    /// <summary>Hours in which some lights change by themselves. The keyboard and the rear lights have one each.</summary>
    public class Schedule
    {
        public const string Off = "off", Dim = "dim", Style = "style";
        public bool On { get; set; }
        public int From { get; set; }       // minutes after midnight
        public int To { get; set; }
        public string Action { get; set; }
        public int Level { get; set; }      // for Dim
        public string StyleId { get; set; } // for Style
        public int Color { get; set; }      // for Style, rear only
        public LightsBefore Before { get; set; } // what to go back to; null outside the hours

        public Schedule() { From = 22 * 60; To = 6 * 60; Action = Off; Level = 20; Color = 0xFF4010; }

        public bool Covers(DateTime now)
        {
            int m = now.Hour * 60 + now.Minute;
            return On && From != To && (From < To ? m >= From && m < To : m >= From || m < To);
        }

        public static string Show(int minutes) { return DateTime.Today.AddMinutes(minutes).ToString("h:mm tt", CultureInfo.InvariantCulture); }

        /// <summary>Accepts 22, 22:30, 10pm, 10:30 p. m.</summary>
        public static bool TryTime(string text, out int minutes)
        {
            minutes = 0;
            var m = Regex.Match((text ?? "").ToLowerInvariant().Replace(" ", "").Replace(".", ""), @"^(\d{1,2})(?::?(\d{2}))?(am|pm|a|p)?$");
            if (!m.Success) return false;
            int h = int.Parse(m.Groups[1].Value), min = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0; string half = m.Groups[3].Value;
            if (min > 59 || h > 23 || half != "" && (h < 1 || h > 12)) return false;
            if (half != "") h = h % 12 + (half[0] == 'p' ? 12 : 0);
            minutes = h * 60 + min; return true;
        }
    }

    /// <summary>The lights as they were when the hours started. Saved, so a restart or a night asleep does not lose them.</summary>
    public class LightsBefore
    {
        public string LightMode { get; set; }
        public int Brightness { get; set; }
        public bool RearOn { get; set; }
        public int RearLevel { get; set; }
        public RearLight Halo { get; set; }
        public RearLight Head { get; set; }
    }

    /// <summary>
    /// At the start of the hours it saves the lights and changes them; at the end it puts them back.
    /// Whatever the user changes in between just stays until the end.
    /// </summary>
    public static class Night
    {
        /// <summary>Returns whether something changed.</summary>
        public static bool Keys(Settings s, DateTime now)
        {
            var n = s.NightKeys;
            if (n.Covers(now) == (n.Before != null)) return false;
            if (n.Before != null) { s.LightMode = n.Before.LightMode; s.Brightness = n.Before.Brightness; n.Before = null; return true; }
            if (s.LightMode == "") return false; // the app is not in charge of the keyboard yet
            n.Before = new LightsBefore { LightMode = s.LightMode, Brightness = s.Brightness };
            if (n.Action == Schedule.Style) s.LightMode = n.StyleId;
            else s.Brightness = n.Action == Schedule.Dim ? Math.Min(s.Brightness, n.Level) : 0; // not the Off style, so Fn+F7 can still bring the light back
            return true;
        }

        public static bool Rear(Settings s, DateTime now)
        {
            var n = s.NightRear;
            if (n.Covers(now) == (n.Before != null)) return false;
            if (n.Before != null) { s.RearOn = n.Before.RearOn; s.RearLevel = n.Before.RearLevel; s.Halo.Take(n.Before.Halo); s.Head.Take(n.Before.Head); n.Before = null; return true; }
            if (s.RearZones == null) return false;
            n.Before = new LightsBefore { RearOn = s.RearOn, RearLevel = s.RearLevel, Halo = s.Halo.Copy(), Head = s.Head.Copy() };
            if (n.Action == Schedule.Dim) s.RearLevel = Math.Min(s.RearLevel, n.Level);
            else if (n.Action == Schedule.Style) foreach (var l in new[] { s.Halo, s.Head }) { l.Mode = n.StyleId; l.Color = n.Color; }
            else s.RearOn = false;
            return true;
        }
    }

    /// <summary>The popup with both schedules.</summary>
    public class NightPanel
    {
        readonly Popup _popup;
        readonly Panel _body;
        readonly Settings _set;
        readonly ColorPicker _picker;
        readonly bool _rear;
        readonly Action<bool> _changed; // true = the rear one

        public NightPanel(Popup popup, Panel body, Settings set, ColorPicker picker, bool rear, Action<bool> changed) { _popup = popup; _body = body; _set = set; _picker = picker; _rear = rear; _changed = changed; }

        public void Open(UIElement under) { _popup.PlacementTarget = under; Draw_(); _popup.IsOpen = true; }

        public void Draw_()
        {
            _body.Children.Clear();
            Section("Keyboard", _set.NightKeys, false, new[] { new[] { "custom", "Custom" } }.Concat(Effects.All.Select(p => new[] { p.Id, p.Name })).OrderBy(x => x[1]).ToArray(), 4);
            if (_rear) Section("Rear Lights", _set.NightRear, true, new[] { new[] { RearLight.Match, "Match Keys" }, new[] { RearLight.Color_, "Color" }, new[] { RearLight.Breathing, "Breathing" }, new[] { RearLight.Cycle, "Color Cycle" } }, 4);
            _body.Children.Add(Gray("Your lights come back at the end. If you change something during those hours, it stays until then.", true));
        }

        void Section(string name, Schedule n, bool rear, string[][] styles, int columns)
        {
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var on = new CheckBox { Content = Ui.T(name), IsChecked = n.On, FontSize = 15, FontWeight = FontWeights.SemiBold }; on.SetResourceReference(FrameworkElement.StyleProperty, "Switch");
            var times = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            times.Children.Add(Time(n, true, rear)); var to = Gray("to", false); to.Margin = new Thickness(10, 0, 10, 0); times.Children.Add(to); times.Children.Add(Time(n, false, rear));
            top.Children.Add(on); top.Children.Add(times); _body.Children.Add(top);

            var rest = new StackPanel(); _body.Children.Add(rest);
            var actions = new UniformGrid { Rows = 1 }; var rail = new Border { Child = actions }; rail.SetResourceReference(FrameworkElement.StyleProperty, "Rail"); rest.Children.Add(rail);
            var more = new StackPanel { Margin = new Thickness(0, 10, 0, 0) }; rest.Children.Add(more);
            rest.Margin = new Thickness(0, 0, 0, 18);
            Action show = () =>
            {
                times.IsEnabled = rest.IsEnabled = n.On; times.Opacity = rest.Opacity = n.On ? 1 : 0.45;
                more.Children.Clear();
                if (n.Action == Schedule.Dim)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 30 }; var label = Gray("Brightness", false); label.Margin = new Thickness(0, 0, 10, 0);
                    var value = Gray(n.Level + "%", false); value.Margin = new Thickness(10, 0, 0, 0);
                    var level = new Slider { Width = 160, Minimum = 5, Maximum = 60, Value = n.Level, LargeChange = 5, VerticalAlignment = VerticalAlignment.Center };
                    level.ValueChanged += (s, e) => { n.Level = (int)level.Value; value.Text = n.Level + "%"; _changed(rear); };
                    row.Children.Add(label); row.Children.Add(level); row.Children.Add(value); more.Children.Add(row);
                }
                else if (n.Action == Schedule.Style)
                {
                    var grid = new UniformGrid { Columns = columns }; Border dot = null;
                    if (rear)
                    {
                        dot = new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Background = Draw.B(n.Color), BorderBrush = Draw.B(0x4A4E57), BorderThickness = new Thickness(2), Cursor = Cursors.Hand, ToolTip = Ui.T("Change the color") };
                        var d = dot; d.MouseLeftButtonUp += (s, e) => _picker.Open(d, n.Color, c => { n.Color = c; d.Background = Draw.B(c); _changed(true); }, () => _popup.IsOpen = true);
                    }
                    Action dots = () => { if (dot != null) dot.Visibility = n.StyleId == RearLight.Color_ || n.StyleId == RearLight.Breathing ? Visibility.Visible : Visibility.Collapsed; };
                    foreach (var x in styles) grid.Children.Add(Choice(x[1], "night style " + name, n.StyleId == x[0], x[0], id => { n.StyleId = id; dots(); _changed(rear); }));
                    more.Children.Add(grid); if (dot != null) { dots(); more.Children.Add(dot); }
                }
            };
            foreach (var a in new[] { new[] { Schedule.Off, "Turn Off" }, new[] { Schedule.Dim, "Dim" }, new[] { Schedule.Style, "Change Style" } })
                actions.Children.Add(Choice(a[1], "night " + name, n.Action == a[0], a[0], id => { n.Action = id; show(); _changed(rear); }));
            on.Click += (s, e) => { n.On = on.IsChecked == true; show(); _changed(rear); };
            show();
        }

        static RadioButton Choice(string text, string group, bool on, string id, Action<string> pick)
        {
            var r = new RadioButton { Content = Ui.T(text), GroupName = group, IsChecked = on, Tag = id }; r.SetResourceReference(FrameworkElement.StyleProperty, "Seg");
            r.Click += (s, e) => pick(id); return r;
        }

        /// <summary>A time to type in, with buttons for half an hour less or more.</summary>
        FrameworkElement Time(Schedule n, bool from, bool rear)
        {
            var box = new TextBox { Width = 74, Text = Schedule.Show(from ? n.From : n.To), TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Draw.B(0xF1F2F4), CaretBrush = Draw.B(0xF1F2F4), Padding = new Thickness(0, 4, 0, 4) };
            System.Windows.Automation.AutomationProperties.SetName(box, from ? "Start time" : "End time");
            Action<int> set = m => { m = (m + 1440) % 1440; int old = from ? n.From : n.To; if (from) n.From = m; else n.To = m; box.Text = Schedule.Show(m); if (m != old) _changed(rear); };
            Action read = () => { int m; set(Schedule.TryTime(box.Text, out m) ? m : from ? n.From : n.To); };
            box.LostKeyboardFocus += (s, e) => read();
            box.KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) read(); };
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            p.Children.Add(Small("−", () => set((from ? n.From : n.To) - 30))); p.Children.Add(box); p.Children.Add(Small("+", () => set((from ? n.From : n.To) + 30)));
            return p;
        }

        static Button Small(string text, Action click) { var b = new Button { Content = text, Focusable = false }; b.SetResourceReference(FrameworkElement.StyleProperty, "Flat"); b.Click += (s, e) => click(); return b; }
        static TextBlock Gray(string text, bool wrap) { return new TextBlock { Text = Ui.T(text), Foreground = Draw.B(0x9A9FA9), VerticalAlignment = VerticalAlignment.Center, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap }; }
    }
}