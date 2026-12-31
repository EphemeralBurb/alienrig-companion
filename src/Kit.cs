using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;

namespace M15Control
{
    /// <summary>The pieces that the pages made in code share, in the look of the window.</summary>
    static class Kit
    {
        public const int Soft = 0x9A9FA9, Text = 0xF1F2F4, Warn = 0xFFB454;
        public static T Style<T>(T e, string style) where T : FrameworkElement { e.SetResourceReference(FrameworkElement.StyleProperty, style); return e; }
        public static Border Card(UIElement child, double l = 0, double t = 0, double r = 0, double b = 0) { return new Border { Child = child, Margin = new Thickness(l, t, r, b), Background = Draw.B(0x17181C), CornerRadius = new CornerRadius(16), Padding = new Thickness(20, 16, 20, 16) }; } // not by its style: Optimize uses that name for something else
        public static Border Box(UIElement child, double bottom = 8) { return new Border { Background = Draw.B(0x1E2025), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 10, 9), Margin = new Thickness(0, 0, 0, bottom), Child = child }; }
        public static TextBlock H(string s, double size = 15) { return new TextBlock { Text = Ui.T(s), FontSize = size, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }; }
        public static TextBlock Title(string s) { return Style(new TextBlock { Text = Ui.T(s) }, "Title"); }
        public static TextBlock Gray(string s, double size = 13) { return new TextBlock { Text = Ui.T(s), FontSize = size, Foreground = Draw.B(Soft), TextWrapping = TextWrapping.Wrap }; }
        public static TextBlock Line(string s, int color = Text) { return new TextBlock { Text = Ui.T(s), Foreground = Draw.B(color), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; }
        public static Button Flat(string text, Action click) { var b = Style(new Button { Content = Ui.T(text), VerticalAlignment = VerticalAlignment.Center }, "Flat"); b.Click += (s, e) => click(); return b; }
        public static CheckBox Switch(string text, bool on, Action<bool> set) { var c = Style(new CheckBox { Content = Ui.T(text), IsChecked = on, VerticalAlignment = VerticalAlignment.Center }, "Switch"); c.Click += (s, e) => set(c.IsChecked == true); return c; }
        public static T At<T>(T e, Dock d, double l = 0, double t = 0, double r = 0, double b = 0) where T : FrameworkElement { DockPanel.SetDock(e, d); e.Margin = new Thickness(l, t, r, b); return e; }
        public static T Cell<T>(T e, int row, int column) where T : UIElement { Grid.SetRow(e, row); Grid.SetColumn(e, column); return e; }
        public static ScrollViewer Scroll(FrameworkElement e) { return new ScrollViewer { Content = e, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }; }

        /// <summary>A row of options of which one is on.</summary>
        public static Border Pills(string group, IEnumerable<string[]> options, string now, Action<string> pick, int columns = 0)
        {
            var g = new UniformGrid { Rows = columns == 0 ? 1 : 0, Columns = columns };
            foreach (var o in options) { string id = o[0]; var r = Style(new RadioButton { Content = Ui.T(o[1]), GroupName = group, IsChecked = id == now, Tag = id }, "Seg"); if (o.Length > 2) r.ToolTip = Ui.T(o[2]); r.Click += (s, e) => pick(id); g.Children.Add(r); }
            return Style(new Border { Child = g, VerticalAlignment = VerticalAlignment.Center }, "Rail");
        }

        public static Border Badge(string name, ImageSource icon, double size)
        {
            var g = new Grid(); if (icon != null) g.Children.Add(new Image { Source = icon, Width = size * 0.62, Height = size * 0.62 });
            else g.Children.Add(new TextBlock { Text = name == "" ? "" : name.Substring(0, 1).ToUpperInvariant(), FontSize = size * 0.42, FontWeight = FontWeights.SemiBold, Foreground = Draw.B(Soft), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(9), Background = Draw.B(0x24272C), Child = g, VerticalAlignment = VerticalAlignment.Center };
        }

        /// <summary>"3.2 GB", or "840 MB" below one.</summary>
        public static string Size(long b)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture; double gb = b / 1073741824.0, mb = b / 1048576.0;
            return gb >= 100 ? gb.ToString("N0", c) + " GB" : gb >= 1 ? gb.ToString("0.0", c) + " GB" : mb >= 1 ? mb.ToString("0", c) + " MB" : b >= 1024 ? b / 1024 + " KB" : b + " bytes";
        }
    }

    /// <summary>A question over the page. It waits for a click and never blocks the app.</summary>
    sealed class Ask : Grid
    {
        readonly TextBlock _title = Kit.H("", 18), _text = Kit.Gray(""); readonly Button _yes, _no; TaskCompletionSource<bool> _answer; readonly Border _box; readonly ContentControl _more = new ContentControl { Focusable = false };
        public Ask()
        {
            Visibility = Visibility.Collapsed; Background = Draw.B(0x0F1012, 0.72); Margin = new Thickness(-12);
            _yes = Kit.Flat("OK", () => Done(true)); _no = Kit.Flat("Cancel", () => Done(false)); _yes.Margin = new Thickness(10, 0, 0, 0); _yes.SetResourceReference(Control.BackgroundProperty, "AccentSoft"); _title.TextWrapping = TextWrapping.Wrap; _text.Margin = new Thickness(0, 8, 0, 0); _text.LineHeight = 20; _more.Margin = new Thickness(0, 10, 0, 0);
            _box = new Border { Width = 480, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Background = Draw.B(0x1E2025), BorderBrush = Draw.B(0x3A3E46), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(24, 20, 24, 20),
                Child = new StackPanel { Children = { _title, _text, _more, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0), Children = { _no, _yes } } } } };
            Children.Add(_box); PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) { Done(false); e.Handled = true; } };
        }
        public bool Open { get { return Visibility == Visibility.Visible; } }

        /// <summary>"yes" is what the button does. Without "cancel" it only tells something.</summary>
        public Task<bool> Show(string title, string text, string yes = "OK", bool cancel = true, FrameworkElement more = null)
        {
            Done(false); _title.Text = Ui.T(title); _text.Text = Ui.T(text); _text.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible; _more.Content = more; _more.Visibility = more == null ? Visibility.Collapsed : Visibility.Visible; _yes.Content = Ui.T(yes); _no.Visibility = cancel ? Visibility.Visible : Visibility.Collapsed; Visibility = Visibility.Visible;
            Motion.Enter(_box, 0, 14); (cancel ? _no : _yes).Focus(); _answer = new TaskCompletionSource<bool>(); return _answer.Task;
        }
        void Done(bool yes) { Visibility = Visibility.Collapsed; var a = _answer; _answer = null; if (a != null) a.TrySetResult(yes); }
    }

    /// <summary>A small message at the bottom of the screen after a shortcut. It never takes the keyboard or a click away from a game.</summary>
    sealed class Osd
    {
        Window _w; TextBlock _title, _text; System.Windows.Threading.DispatcherTimer _off;
        public string Said { get; private set; }

        public void Say(string title, string text)
        {
            Said = title + ": " + text;
            if (_w == null)
            {
                _title = Kit.Gray("", 12); _text = new TextBlock { FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Draw.B(Kit.Text), Margin = new Thickness(0, 1, 0, 0) };
                _w = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Focusable = false, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.Manual, Left = -9000, Title = AppInfo.Name + " message",
                    FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), Content = new Border { Background = Draw.B(0x17181C, 0.96), BorderBrush = Draw.B(0x3A3E46), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(24, 12, 24, 14), MinWidth = 200, Child = new StackPanel { Children = { _title, _text } } } };
                _w.SourceInitialized += (s, e) => Quiet.Make(_w, true);
                _off = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.8) }; _off.Tick += (s, e) => { _off.Stop(); _w.Hide(); };
            }
            _title.Text = title; _text.Text = text; _w.Show(); _w.UpdateLayout(); var a = SystemParameters.WorkArea; _w.Left = a.Left + (a.Width - _w.ActualWidth) / 2; _w.Top = a.Bottom - _w.ActualHeight - 70; _off.Stop(); _off.Start();
        }
        public void Close() { if (_w != null) { _off.Stop(); _w.Close(); _w = null; } }
    }

    static class Quiet
    {
        /// <summary>The window never becomes the active one and is not in Alt+Tab. "through" = clicks go to what is behind.</summary>
        public static void Make(Window w, bool through) { var h = new WindowInteropHelper(w).Handle; SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x08000000 | 0x80 | (through ? 0x20 : 0)); }
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    }
}
