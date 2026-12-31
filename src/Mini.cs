using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace M15Control
{
    public class MiniOptions
    {
        public bool On { get; set; } public bool Tall { get; set; }     // one below the other
        public int Size { get; set; } public int Solid { get; set; }    // percent
        public double X { get; set; } public double Y { get; set; } public bool Placed { get; set; }
        public List<string> Items { get; set; }

        public static readonly string[][] All = { new[] { "cpu", "CPU" }, new[] { "gpu", "GPU" }, new[] { "fps", "FPS" }, new[] { "fans", "Fans" }, new[] { "memory", "Memory" }, new[] { "battery", "Battery" }, new[] { "profile", "Profile" }, new[] { "time", "Time" } };
        /// <summary>Where it sits. Free = where the user dragged it.</summary>
        public static readonly string[][] Spots = { new[] { "tl", "Top Left" }, new[] { "t", "Top" }, new[] { "tr", "Top Right" }, new[] { "bl", "Bottom Left" }, new[] { "b", "Bottom" }, new[] { "br", "Bottom Right" } };
        public const string Free = "free"; public string Spot { get; set; }
        public MiniOptions() { Size = 100; Solid = 90; Items = new List<string> { "cpu", "gpu", "fans", "battery" }; }
        public void Fix() { Size = Size == 0 ? 100 : Math.Max(80, Math.Min(180, Size)); Solid = Solid == 0 ? 90 : Math.Max(30, Math.Min(100, Solid)); Items = All.Select(a => a[0]).Where(a => Items == null || Items.Contains(a)).ToList(); if (Items.Count == 0) Items.Add("cpu"); if (double.IsNaN(X) || double.IsNaN(Y) || double.IsInfinity(X) || double.IsInfinity(Y)) { Placed = false; if (Spot == Free) Spot = null; } if (Spot != Free && !Spots.Any(s => s[0] == Spot)) Spot = Placed ? Free : "tr"; }
        public static double Left(string spot, double from, double to, double width) { return spot.EndsWith("l") ? from + 16 : spot.EndsWith("r") ? to - width - 16 : from + (to - from - width) / 2; }
        public static double Top(string spot, double from, double to, double height) { return spot.StartsWith("t") ? from + 16 : to - height - 16; }
    }

    /// <summary>What the mini monitor shows. -1 = no reading.</summary>
    public sealed class MiniData { public int CpuTemp = -1, GpuTemp = -1, CpuRpm = -1, GpuRpm = -1, Charge = -1, Fps = -1; public Load Load = new Load(); public string Profile = ""; }

    /// <summary>The readings of the mini monitor. The window and its preview in Settings share it.</summary>
    sealed class MiniView : Border
    {
        readonly MiniOptions _o; readonly StackPanel _list = new StackPanel(); readonly Dictionary<string, TextBlock> _values = new Dictionary<string, TextBlock>();
        public MiniView(MiniOptions o) { _o = o; CornerRadius = new CornerRadius(12); BorderBrush = Draw.B(0x3A3E46); BorderThickness = new Thickness(1); Padding = new Thickness(14, 8, 14, 9); Child = _list; Build(); }

        /// <summary>After a change in what it shows or how.</summary>
        public void Build()
        {
            _list.Children.Clear(); _values.Clear(); _list.Orientation = _o.Tall ? Orientation.Vertical : Orientation.Horizontal; Background = Draw.B(0x17181C, _o.Solid / 100.0); LayoutTransform = new ScaleTransform(_o.Size / 100.0, _o.Size / 100.0);
            foreach (string id in _o.Items)
            {
                var label = new TextBlock { Text = MiniOptions.All.First(a => a[0] == id)[1], FontSize = 11, Foreground = Draw.B(id == "cpu" ? 0x4FB3FF : id == "gpu" ? 0xFFA24F : id == "fps" ? 0x6FE08A : Kit.Soft), Width = _o.Tall ? 54 : double.NaN, VerticalAlignment = VerticalAlignment.Center };
                var value = _values[id] = new TextBlock { Text = "–", FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center }; bool first = _list.Children.Count == 0;
                _list.Children.Add(new StackPanel { Orientation = _o.Tall ? Orientation.Horizontal : Orientation.Vertical, Margin = first ? new Thickness() : _o.Tall ? new Thickness(0, 4, 0, 0) : new Thickness(18, 0, 0, 0), Children = { label, value } });
            }
        }

        static string Join(params string[] parts) { string s = string.Join("  ", parts.Where(p => p != null)); return s == "" ? "–" : s; }
        public static string Value(string id, MiniData d)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture; Func<double, string, string> n = (v, unit) => v < 0 ? null : Math.Round(v).ToString("N0", c) + unit;
            switch (id)
            {
                case "cpu": return Join(n(d.CpuTemp, "°"), n(d.Load.Cpu, "%"), n(d.Load.Watts, " W"));
                case "gpu": return Join(n(d.GpuTemp, "°"), n(d.Load.Gpu, "%"));
                case "fps": return Join(n(d.Fps, ""));
                case "time": return DateTime.Now.ToShortTimeString();
                case "fans": return d.CpuRpm < 0 ? "–" : n(d.CpuRpm, "") + " / " + n(d.GpuRpm, "");
                case "memory": return d.Load.MemoryAll == 0 ? "–" : (d.Load.MemoryUsed / 1073741824.0).ToString("0.0", c) + " GB  " + d.Load.Memory + "%";
                case "battery": return Join(n(d.Charge, "%"));
                default: return d.Profile;
            }
        }

        public void Show(MiniData d)
        {
            foreach (var v in _values) { v.Value.Text = Value(v.Key, d); if (v.Key == "cpu") v.Value.Foreground = Draw.B(d.CpuTemp >= 95 ? 0xFF6A5A : Kit.Text); if (v.Key == "gpu") v.Value.Foreground = Draw.B(d.GpuTemp >= 85 ? 0xFF6A5A : Kit.Text); }
        }
    }

    /// <summary>A small window that stays above the others and never takes the keyboard. Drag it anywhere, and double-click opens the app.</summary>
    sealed class MiniWindow
    {
        readonly MiniOptions _o; readonly Window _w; readonly MiniView _box; bool _drag;
        public Window Window { get { return _w; } }

        public MiniWindow(MiniOptions o, Action open, Action moved)
        {
            _o = o; _box = new MiniView(o);
            _w = new Window { Title = AppInfo.Name + " Mini", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ShowInTaskbar = false, ShowActivated = false, Topmost = true, ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.Manual, Content = _box, FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), Foreground = Draw.B(Kit.Text) };
            _w.SourceInitialized += (s, e) => Quiet.Make(_w, false);
            _w.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) { open(); return; } double x = _w.Left, y = _w.Top; _drag = true; try { _w.DragMove(); } catch (InvalidOperationException) { return; } finally { _drag = false; } if (Math.Abs(_w.Left - x) + Math.Abs(_w.Top - y) < 4) { Place(); return; } Keep(); Dropped(); moved(); };
        }

        /// <summary>Near one of the places it stays there, also when it gets wider. Anywhere else it is free.</summary>
        public void Dropped()
        {
            var a = SystemParameters.WorkArea; var near = MiniOptions.Spots.FirstOrDefault(s => Math.Abs(MiniOptions.Left(s[0], a.Left, a.Right, _w.ActualWidth) - _w.Left) < 28 && Math.Abs(MiniOptions.Top(s[0], a.Top, a.Bottom, _w.ActualHeight) - _w.Top) < 28);
            _o.Spot = near == null ? MiniOptions.Free : near[0]; _o.Placed = near == null; _o.X = _w.Left; _o.Y = _w.Top; Place();
        }

        void Place()
        {
            if (_drag || _o.Spot == MiniOptions.Free) return; var a = SystemParameters.WorkArea; double x = MiniOptions.Left(_o.Spot, a.Left, a.Right, _w.ActualWidth), y = MiniOptions.Top(_o.Spot, a.Top, a.Bottom, _w.ActualHeight);
            if (Math.Abs(x - _w.Left) > 0.5) _w.Left = x; if (Math.Abs(y - _w.Top) > 0.5) _w.Top = y;
        }

        public void Build() { _box.Build(); }
        public void Show(MiniData d)
        {
            _box.Show(d); if (!_w.IsVisible) { _w.Show(); if (_o.Spot == MiniOptions.Free) { _w.Left = _o.X; _w.Top = _o.Y; _w.UpdateLayout(); Keep(); } } _w.UpdateLayout(); Place();
        }

        /// <summary>Back inside the screens that are connected now.</summary>
        void Keep()
        {
            double l = SystemParameters.VirtualScreenLeft, t = SystemParameters.VirtualScreenTop, r = l + SystemParameters.VirtualScreenWidth, b = t + SystemParameters.VirtualScreenHeight;
            _w.Left = Math.Max(l, Math.Min(r - Math.Max(60, _w.ActualWidth), _w.Left)); _w.Top = Math.Max(t, Math.Min(b - Math.Max(30, _w.ActualHeight), _w.Top));
        }
        public void Hide() { _w.Hide(); }
        public void Close() { _w.Close(); }
    }
}
