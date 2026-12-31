using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace M15Control
{
    /// <summary>Movements in the window. Off for screenshots, while the window is hidden, and if Windows has its animations off.</summary>
    static class Motion
    {
        public static bool On = Wanted;
        /// <summary>Extra frames between those of the keyboard. Off on battery.</summary>
        public static bool Rich = true;
        public static bool Wanted { get { return SystemParameters.ClientAreaAnimation; } }

        static DoubleAnimation Ease(int ms, int fps)
        {
            var a = new DoubleAnimation { Duration = TimeSpan.FromMilliseconds(ms), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            if (fps > 0) Timeline.SetDesiredFrameRate(a, fps); // otherwise as smooth as the screen allows
            return a;
        }

        public static void To(UIElement e, DependencyProperty p, double value, int ms, int fps = 0)
        {
            if (!On || !e.IsVisible) { e.BeginAnimation(p, null); e.SetValue(p, value); return; }
            var a = Ease(ms, fps > 0 ? fps : ms > 400 ? 60 : 0); a.To = value;
            e.BeginAnimation(p, a);
        }

        /// <summary>From 0 to 1 at a steady pace, for mixing two pictures.</summary>
        public static void Blend(UIElement e, DependencyProperty p, int ms, int fps)
        {
            var a = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(ms)); Timeline.SetDesiredFrameRate(a, fps); e.BeginAnimation(p, a);
        }

        /// <summary>Something just appeared: it fades in while it moves to its place.</summary>
        public static void Enter(FrameworkElement e, double dx, double dy, int ms = 240)
        {
            if (!On || !e.IsVisible) return;
            Slide(e, dx, dy, ms);
            var a = Ease(ms, 0); a.From = 0; a.FillBehavior = FillBehavior.Stop; e.BeginAnimation(UIElement.OpacityProperty, a);
        }

        static void Slide(UIElement e, double dx, double dy, int ms)
        {
            var t = new TranslateTransform(); e.RenderTransform = t;
            var x = Ease(ms, 0); x.From = dx; x.To = 0; var y = Ease(ms, 0); y.From = dy; y.To = 0;
            t.BeginAnimation(TranslateTransform.XProperty, x); t.BeginAnimation(TranslateTransform.YProperty, y);
        }

        static RadioButton _left; static int _leftAt;

        /// <summary>For every option and slider: the mark slides from the old option to the new one, and the slider moves instead of jumping.</summary>
        public static void Init()
        {
            EventManager.RegisterClassHandler(typeof(RadioButton), ToggleButton.UncheckedEvent, new RoutedEventHandler((s, e) => { _left = (RadioButton)s; _leftAt = Environment.TickCount; }));
            EventManager.RegisterClassHandler(typeof(RadioButton), ToggleButton.CheckedEvent, new RoutedEventHandler((s, e) =>
            {
                var now = (RadioButton)s; var old = _left; _left = null;
                if (!On || old == null || old == now || old.Parent != now.Parent || Environment.TickCount - _leftAt > 100 || !now.IsVisible || !old.IsVisible || now.Template == null) return;
                var mark = now.Template.FindName("mark", now) as UIElement; if (mark == null) return;
                Point from = old.TranslatePoint(new Point(), now); Slide(mark, from.X, from.Y, 260);
            }));
            EventManager.RegisterClassHandler(typeof(Slider), RangeBase.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>((s, e) =>
            {
                var slider = (Slider)s; if (slider.Template == null) return;
                var track = slider.Template.FindName("PART_Track", slider) as Track; if (track == null) return;
                if (!On || !slider.IsVisible || track.Thumb.IsDragging) { track.BeginAnimation(Track.ValueProperty, null); return; }
                var a = Ease(200, 0); a.From = track.HasAnimatedProperties ? track.Value : e.OldValue; a.To = e.NewValue; a.FillBehavior = FillBehavior.Stop;
                track.BeginAnimation(Track.ValueProperty, a);
            }));
        }
    }
    /// <summary>Temperature ring with the part name, a fan that turns with the real one, and its speed.</summary>
    public class FanGauge : Grid
    {
        class Ring : FrameworkElement
        {
            public static readonly DependencyProperty ValueProperty = DependencyProperty.Register("Value", typeof(double), typeof(Ring), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
            public int Color, Limit;
            public bool Known;

            static Geometry Arc(Point c, double r, double from, double to)
            {
                Func<double, Point> at = deg => new Point(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
                var g = new StreamGeometry();
                using (var x = g.Open()) { x.BeginFigure(at(from), false, false); x.ArcTo(at(to), new Size(r, r), 0, to - from > 180, SweepDirection.Clockwise, true, true); }
                g.Freeze(); return g;
            }

            static Pen Round(int color, double w, double o) { var p = new Pen(Draw.B(color, o), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }

            protected override void OnRender(DrawingContext d)
            {
                double v = (double)GetValue(ValueProperty), r = Math.Min(ActualWidth, ActualHeight) / 2 - 6;
                if (r < 10) return;
                var c = new Point(ActualWidth / 2, ActualHeight / 2 + 3);
                Func<double, double> deg = t => 135 + 270 * Math.Max(0, Math.Min(1, (t - 30) / 70));
                int color = v >= Limit - 5 ? 0xFF5A4F : Color;
                d.DrawGeometry(null, Round(0x26282E, 7, 1), Arc(c, r, 135, 405));
                d.DrawGeometry(null, Round(0xFF5A4F, 7, 0.25), Arc(c, r, deg(Limit), 405));
                if (Known && deg(v) > 136) { d.DrawGeometry(null, Round(color, 13, 0.14), Arc(c, r, 135, deg(v))); d.DrawGeometry(null, Round(color, 7, 1), Arc(c, r, 135, deg(v))); }
                var s = Draw.T(Known ? Math.Round(v) + "°" : "–", 25, Draw.B(0xF2F4F7)); s.SetFontWeight(FontWeights.SemiBold);
                d.DrawText(s, new Point(c.X - s.Width / 2 + (Known ? 3 : 0), c.Y - s.Height / 2 - 1));
            }
        }

        class Blades : FrameworkElement
        {
            readonly RotateTransform _turn = new RotateTransform();
            public int Color;
            int _rpm;
            public Blades() { Width = Height = 20; RenderTransform = _turn; RenderTransformOrigin = new Point(0.5, 0.5); }

            protected override void OnRender(DrawingContext d)
            {
                Brush b = Draw.B(Color, 0.9);
                for (int i = 0; i < 4; i++)
                {
                    d.PushTransform(new RotateTransform(i * 90, 10, 10));
                    d.DrawGeometry(b, null, Blade);
                    d.Pop();
                }
                d.DrawEllipse(Draw.B(0x17181C), null, new Point(10, 10), 3.2, 3.2);
                d.DrawEllipse(b, null, new Point(10, 10), 2, 2);
            }
            static readonly Geometry Blade = Geometry.Parse("M10,10 C5.5,7 5.5,1.5 11,0.5 C16,0.5 17,4.5 10,10 Z");

            /// <summary>One visible turn per second for every 3000 real RPM. Small changes do not restart it.</summary>
            public void Spin(int rpm)
            {
                if (!Motion.On) rpm = 0;
                if (rpm == _rpm || rpm > 0 && _rpm > 0 && Math.Abs(rpm - _rpm) < _rpm * 0.06) return;
                _rpm = rpm;
                double now = _turn.Angle % 360;
                if (rpm < 200) { _turn.BeginAnimation(RotateTransform.AngleProperty, null); _turn.Angle = now; return; }
                var a = new DoubleAnimation(now, now + 360, TimeSpan.FromSeconds(3000.0 / rpm)) { RepeatBehavior = RepeatBehavior.Forever };
                Timeline.SetDesiredFrameRate(a, Motion.Rich ? 60 : 24);
                _turn.BeginAnimation(RotateTransform.AngleProperty, a);
            }
        }

        readonly Ring _ring; readonly Blades _blades;
        readonly TextBlock _rpm, _boost;
        string _was;
        static readonly DependencyProperty RpmProperty = DependencyProperty.Register("Rpm", typeof(double), typeof(FanGauge), new PropertyMetadata(-1.0, (o, e) => ((FanGauge)o)._rpm.Text = Math.Round((double)e.NewValue).ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " RPM"));

        public FanGauge(string part, string model, int color, int limit)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) }); ColumnDefinitions.Add(new ColumnDefinition());
            _ring = new Ring { Color = color, Limit = limit, Height = 96, Width = 96 };
            _blades = new Blades { Color = color, Margin = new Thickness(0, 0, 8, 0) };
            _rpm = new TextBlock { FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            _boost = new TextBlock { FontSize = 12, Foreground = Draw.B(0x9A9FA9), Margin = new Thickness(0, 3, 0, 0) };
            var fan = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 9, 0, 0) };
            fan.Children.Add(_blades); fan.Children.Add(_rpm);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            text.Children.Add(new TextBlock { Text = part, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Draw.B(color) });
            text.Children.Add(new TextBlock { Text = model, FontSize = 12, Foreground = Draw.B(0x9A9FA9) });
            text.Children.Add(fan); text.Children.Add(_boost);
            Grid.SetColumn(text, 1);
            Children.Add(_ring); Children.Add(text);
        }

        public void Show(int temp, int rpm, string detail)
        {
            bool first = !_ring.Known; _ring.Known = true;
            if (first) _ring.InvalidateVisual();
            Motion.To(_ring, Ring.ValueProperty, temp, 700);
            string now = rpm + detail; _blades.Spin(rpm); if (now == _was) return; _was = now;
            if (first) SetValue(RpmProperty, (double)rpm); else Motion.To(this, RpmProperty, rpm, 700, 30);
            _boost.Text = detail;
        }

        public void Rest() { _blades.Spin(0); }
    }

    /// <summary>A tiny keyboard showing what a light preset looks like. It moves only under the mouse.</summary>
    public class LightThumb : FrameworkElement
    {
        readonly LightPreset _preset; readonly Func<LightParams> _params; readonly Func<int[]> _still;
        readonly Reaction _react = new Reaction();
        readonly double _start;
        double _clock;
        DispatcherTimer _timer;

        public LightThumb(LightPreset preset, Func<LightParams> p, Func<int[]> still)
        {
            _preset = preset; _params = p; _still = still;
            Height = 36; 
            _start = 1.3;
            if (preset != null && preset.Reactive)
            {
                // A made-up press in the middle; the heat map and the meter need a bit more.
                Action<string, double> hit = (label, at) => _react.Hits.Add(new Reaction.Hit { Key = Layout.Keys.First(k => k.Label == label), At = at, Seed = _react.Hits.Count });
                if (preset.Id == "meter") for (int i = 0; i < 6; i++) hit("G", i * 0.1); else { hit("G", 0); if (preset.Id == "afterglow") { hit("S", 0.1); hit("K", 0.2); hit("9", 0.25); } }
                foreach (var k in new[] { "E", "Space", "A", "T", "S", "O" }) _react.Counts[Layout.Keys.FindIndex(x => x.Label == k)] = 30;
                foreach (var k in new[] { "R", "I", "N", "L", "D", "W" }) _react.Counts[Layout.Keys.FindIndex(x => x.Label == k)] = 9;
                _start = preset.Id == "meter" ? 0.7 : preset.Id == "ripple" ? 0.42 : preset.Id == "rainbowring" ? 0.45 : 0.16;
            }
            _clock = _start;
        }

        /// <summary>Called when the tile gains or loses the mouse.</summary>
        public void Play(bool on)
        {
            if (_preset == null || !_preset.Animated) return;
            if (on && _timer == null)
            {
                if (_preset.Reactive) _clock = 0;
                _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(30) }; var time = System.Diagnostics.Stopwatch.StartNew();
                _timer.Tick += (s, e) => { double dt = Math.Min(0.1, time.Elapsed.TotalSeconds); time.Restart(); _clock += dt * Effects.Rate(_params().Speed); if (_preset.Reactive && _clock > Math.Min(_preset.Life, 2)) _clock = 0; InvalidateVisual(); };
                _timer.Start();
            }
            else if (!on && _timer != null) { _timer.Stop(); _timer = null; _clock = _start; InvalidateVisual(); }
        }

        protected override void OnRender(DrawingContext d)
        {
            int[] f = _preset != null ? _preset.Frame(_clock, _params(), _react) : _still();
            // Whole screen pixels, so every key has the same sharp edges.
            var source = PresentationSource.FromVisual(this);
            double dpi = source != null ? source.CompositionTarget.TransformToDevice.M11 : 2;
            Func<double, double> px = v => Math.Round(v * dpi) / dpi;
            double u = ActualWidth / Layout.Width, h = ActualHeight / Layout.Height, gap = Math.Max(1, Math.Round(dpi)) / dpi;
            for (int i = 0; i < f.Length; i++)
            {
                Key k = Layout.Keys[i];
                double x = px(k.X * u), y = px(k.Y * h);
                var r = new Rect(x, y, Math.Max(1, px((k.X + k.W) * u) - x - gap), Math.Max(1, px((k.Y + k.H) * h) - y - gap));
                d.DrawRoundedRectangle(Draw.B(Effects.Mix(0x2C2F36, f[i], Math.Min(1, 0.25 + ((f[i] >> 16 & 255) + (f[i] >> 8 & 255) + (f[i] & 255)) / 160.0) * (f[i] == 0 ? 0 : 1))), null, r, 1.2, 1.2);
            }
        }
    }
}