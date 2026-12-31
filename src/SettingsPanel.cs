using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace M15Control
{
    /// <summary>The Settings page: mini monitor, shortcuts and backups.</summary>
    sealed class SettingsPanel
    {
        readonly Settings _set; readonly HotKeys _keys; readonly Action _mini, _shortcuts; readonly StackPanel _rows = new StackPanel(); readonly CheckBox _on; string _asking; readonly Dictionary<string, Button> _buttons = new Dictionary<string, Button>();
        public readonly Ask Ask = new Ask(); public FrameworkElement View { get; private set; } public FrameworkElement MiniCard { get; private set; } public FrameworkElement KeysCard { get; private set; } public FrameworkElement BackupCard { get; private set; } public MiniView Preview { get; private set; } public bool Asking { get { return _asking != null; } }
        readonly Button _undo; readonly TextBlock _said = Kit.Gray(""), _note; readonly Border _spots; readonly Viewbox _where;

        /// <summary>"mini" and "shortcuts" are called after a change. "save", "restore" and "undo" do the backups.</summary>
        public SettingsPanel(Settings set, HotKeys keys, Action mini, Action shortcuts, Action save, Action restore, Action undo)
        {
            _set = set; _keys = keys; _mini = mini; _shortcuts = shortcuts; var o = set.Mini;
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.08, GridUnitType.Star) });
            var left = new Grid(); left.RowDefinitions.Add(new RowDefinition()); left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); g.Children.Add(left);

            _on = Kit.Switch("", o.On, v => { o.On = v; _mini(); }); System.Windows.Automation.AutomationProperties.SetName(_on, "Mini Monitor");
            var items = new UniformGrid { Columns = 4, Margin = new Thickness(0, 5, -8, 0) };
            foreach (var a in MiniOptions.All) { string id = a[0]; var t = Kit.Style(new ToggleButton { Content = Ui.T(a[1]), IsChecked = o.Items.Contains(id), Margin = new Thickness(0, 0, 8, 8) }, "Flat"); t.Click += (s, e) => { if (t.IsChecked == true) o.Items.Add(id); else if (o.Items.Count > 1) o.Items.Remove(id); else t.IsChecked = true; o.Fix(); _mini(); }; items.Children.Add(t); }
            var shape = Kit.Pills("mini shape", new[] { new[] { "", "In a Row" }, new[] { "tall", "Stacked" } }, o.Tall ? "tall" : "", v => { o.Tall = v != ""; _mini(); }); shape.Margin = new Thickness(0, 4, 0, 14);
            _spots = Kit.Pills("mini spot", MiniOptions.Spots.Select(s => new[] { s[0], s[1], s[1] }), o.Spot, v => { o.Spot = v; o.Placed = false; _mini(); }); _spots.Margin = new Thickness(0, 4, 0, 14); foreach (RadioButton r in ((UniformGrid)_spots.Child).Children) { r.Content = Screen((string)r.Tag); System.Windows.Automation.AutomationProperties.SetName(r, MiniOptions.Spots.First(s => s[0] == (string)r.Tag)[1]); }
            var places = new Grid(); places.ColumnDefinitions.Add(new ColumnDefinition()); places.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) }); places.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) }); places.Children.Add(new StackPanel { Children = { Label("Layout"), shape } }); places.Children.Add(Kit.Cell(new StackPanel { Children = { Label("Position"), _spots } }, 0, 2));
            var top = new StackPanel { Children = { new DockPanel { Children = { Kit.At(_on, Dock.Right), Kit.H("Mini Monitor", 18) } }, Note("A small window that stays above your games and programs. Pick a corner or drag it anywhere, and double-click it to open the app. FPS counts the frames of the game in front."), Label("Shows"), items, places, Bar("Size", 80, 180, o.Size, v => o.Size = v), Bar("Opacity", 30, 100, o.Solid, v => o.Solid = v) } };
            Preview = new MiniView(o); var back = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(0x2B, 0x4A, 0x5E), System.Windows.Media.Color.FromRgb(0x5A, 0x3A, 0x6B), 30); // something behind it, so the opacity can be seen
            var room = new Border { Background = back, CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 12, 0, 0), Child = _where = new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = Preview } };
            var card = new Grid(); card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); card.RowDefinitions.Add(new RowDefinition()); card.Children.Add(top); card.Children.Add(Kit.Cell(room, 1, 0)); left.Children.Add(MiniCard = Kit.Card(card));

            _undo = Kit.Flat("Undo Last Restore", undo); _undo.Margin = new Thickness(8, 0, 0, 0); _said.Margin = new Thickness(0, 10, 0, 0); _said.Visibility = Visibility.Collapsed;
            left.Children.Add(BackupCard = Kit.Cell(Kit.Card(new StackPanel { Children = { Kit.H("Backup", 18), Note("One file with your fans, lights, profiles, limits and shortcuts. It does not include what Optimize changed in Windows."), new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0), Children = { Kit.Flat("Save Backup", save), With(Kit.Flat("Restore", restore), 8), _undo } }, _said } }, 0, 14), 1, 0));

            _note = Note("They work in any program. Click one to change it, then press the new keys. The Fn keys of the laptop work too.");
            var reset = Kit.Flat("Reset", () => { _set.Shortcuts = Shortcut.Fix(null, _set.Made); _shortcuts(); Rows(); });
            g.Children.Add(KeysCard = Kit.Cell(Kit.Card(new DockPanel { Children = { Kit.At(new StackPanel { Children = { new DockPanel { Children = { Kit.At(reset, Dock.Right), Kit.H("Shortcuts", 18) } }, _note } }, Dock.Top, 0, 0, 0, 10), Kit.Scroll(_rows) } }), 0, 2));
            g.Children.Add(Ask); Grid.SetColumnSpan(Ask, 3); View = g; Rows(); Undo(false); Spot();
        }

        static T With<T>(T e, double left) where T : FrameworkElement { e.Margin = new Thickness(left, 0, 0, 0); return e; }
        static TextBlock Note(string s) { var t = Kit.Gray(s); t.Margin = new Thickness(0, 4, 0, 0); return t; }
        static TextBlock Label(string s) { var t = Kit.Gray(s, 12); t.Margin = new Thickness(0, 14, 0, 0); return t; }
        FrameworkElement Bar(string name, int from, int to, int now, Action<int> set)
        {
            var value = Kit.Line(now + "%"); value.Width = 46; value.TextAlignment = TextAlignment.Right; var s = new Slider { Minimum = from, Maximum = to, Value = now, TickFrequency = 5, IsSnapToTickEnabled = true, SmallChange = 5, LargeChange = 10 }; System.Windows.Automation.AutomationProperties.SetName(s, name);
            s.ValueChanged += (o, e) => { set((int)s.Value); value.Text = (int)s.Value + "%"; _mini(); }; var label = Kit.Line(name, Kit.Soft); label.Width = 60; return new DockPanel { Height = 30, Children = { label, Kit.At(value, Dock.Right), s } };
        }

        public void Undo(bool can) { _undo.Visibility = can ? Visibility.Visible : Visibility.Collapsed; }
        public void Say(string text) { _said.Text = Ui.T(text); _said.Visibility = Visibility.Visible; }
        public void Mini() { Preview.Build(); _on.IsChecked = _set.Mini.On; Spot(); }

        /// <summary>A small screen with a mark in one place.</summary>
        static FrameworkElement Screen(string spot)
        {
            var mark = new Border { Width = 7, Height = 4, CornerRadius = new CornerRadius(1), Margin = new Thickness(1.5), Background = Draw.B(Kit.Text), HorizontalAlignment = spot.Length == 1 ? HorizontalAlignment.Center : spot[1] == 'l' ? HorizontalAlignment.Left : HorizontalAlignment.Right, VerticalAlignment = spot[0] == 't' ? VerticalAlignment.Top : VerticalAlignment.Bottom };
            return new Border { Width = 20, Height = 14, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), BorderBrush = Draw.B(Kit.Soft), Child = mark };
        }

        /// <summary>The preview sits where the real one does.</summary>
        void Spot()
        {
            string s = _set.Mini.Spot; foreach (RadioButton r in ((UniformGrid)_spots.Child).Children) r.IsChecked = (string)r.Tag == s; bool free = s == MiniOptions.Free;
            _where.HorizontalAlignment = free || s.Length == 1 ? HorizontalAlignment.Center : s[1] == 'l' ? HorizontalAlignment.Left : HorizontalAlignment.Right; _where.VerticalAlignment = free ? VerticalAlignment.Center : s[0] == 't' ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        }

        // ---------- shortcuts ----------

        public void Rows()
        {
            _rows.Children.Clear(); _buttons.Clear(); string group = "";
            foreach (var s in _set.Shortcuts)
            {
                var one = s; string kind = s.Action.StartsWith(Shortcut.Profile) ? "Profiles" : "Quick Changes"; if (kind != group) { group = kind; _rows.Children.Add(Label(kind)); }
                bool taken = _keys.Taken.Contains(s.Action); var b = Kit.Flat(Shortcut.Show(s.Keys), () => Start(one)); b.Width = 168; if (taken) { b.Foreground = Draw.B(Kit.Warn); b.ToolTip = Ui.T("Another program already uses these keys. Pick others."); } System.Windows.Automation.AutomationProperties.SetName(b, Shortcut.Name(s.Action, _set) + " shortcut");
                _buttons[s.Action] = b; var name = Kit.Line(Shortcut.Name(s.Action, _set)); _rows.Children.Add(new DockPanel { Height = 33, Children = { Kit.At(b, Dock.Right), name } });
            }
        }

        void Start(Shortcut s)
        {
            if (_asking != null) { string was = _asking; Stop(); if (was == s.Action) return; }
            _asking = s.Action; _keys.Clear(); _buttons[s.Action].Content = Ui.T("Press the keys…"); _buttons[s.Action].Focus(); _note.Text = Ui.T("Esc cancels, and Delete leaves it without keys. Use an F key with Ctrl or Alt, a letter with Ctrl and Shift, or a special key of the laptop."); var f = Changed; if (f != null) f();
        }
        /// <summary>The same from another page: "say" gets what to show there, and null at the end. Asking again for the same one stops it.</summary>
        public void Listen(string action, Action<string> say)
        {
            string was = _asking; Stop(); if (action == null || was == action) return;
            _asking = action; _say = say; _keys.Clear(); say("Press the new keys. Esc cancels, Delete removes."); var f = Changed; if (f != null) f();
        }
        Action<string> _say;
        /// <summary>Started or stopped waiting for keys.</summary>
        public event Action Changed;

        public void Stop() { if (_asking == null) return; _asking = null; var say = _say; _say = null; _shortcuts(); Rows(); if (say != null) say(null); var f = Changed; if (f != null) f(); }

        /// <summary>From the window, while it waits. True = the key is not for anything else.</summary>
        public bool Pressed(KeyEventArgs e)
        {
            if (_asking == null) return false; var k = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            if (k == System.Windows.Input.Key.Escape) { Stop(); return true; }
            if ((k == System.Windows.Input.Key.Delete || k == System.Windows.Input.Key.Back) && Keyboard.Modifiers == ModifierKeys.None) { Take(""); return true; }
            string keys = Shortcut.From(e); if (keys != null) Take(keys); return true;
        }

        /// <summary>The new keys. If another action had them, it loses them.</summary>
        public void Take(string keys)
        {
            if (_asking == null) return; if (!Shortcut.Good(keys)) { string no = Shortcut.Show(keys) + " would stop working in your other programs. Use an F key with Ctrl or Alt, or a letter with Ctrl and Shift."; if (_say != null) _say(no); else _note.Text = Ui.T(no); return; }
            foreach (var s in _set.Shortcuts) if (s.Action == _asking) s.Keys = keys; else if (keys != "" && s.Keys == keys) s.Keys = "";
            Stop();
        }
    }
}
