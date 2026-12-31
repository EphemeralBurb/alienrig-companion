using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace M15Control
{
    /// <summary>All text in the window goes through here. Set Caps to true to show everything in capitals.</summary>
    static class Ui
    {
        public static readonly bool Caps = false;
        public static string T(string s) { return s == null || !Caps ? s : s.ToUpperInvariant(); }

        /// <summary>Applies it to everything written in Window.xaml.</summary>
        public static void Apply(DependencyObject o)
        {
            if (!Caps) return; // and leave the bindings alone
            var text = o as System.Windows.Controls.TextBlock; if (text != null) text.Text = T(text.Text);
            var content = o as System.Windows.Controls.ContentControl; if (content != null && !(o is Window) && content.Content is string) content.Content = T((string)content.Content);
            var e = o as FrameworkElement; if (e != null && e.ToolTip is string) e.ToolTip = T((string)e.ToolTip);
            foreach (var child in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>().ToList()) Apply(child);
        }
    }

    static class Draw
    {
        static readonly Typeface Face = new Typeface("Segoe UI");
        // Animations use the same colors again and again, so brushes and pens are kept. Only the UI thread draws.
        static readonly Dictionary<long, Brush> Brushes_ = new Dictionary<long, Brush>();
        static readonly Dictionary<long, Pen> Pens = new Dictionary<long, Pen>();
        const int Most = 6000;

        public static Brush B(int rgb, double opacity = 1)
        {
            long id = (long)(opacity * 255 + 0.5) << 24 | (uint)(rgb & 0xFFFFFF); Brush known;
            if (Brushes_.TryGetValue(id, out known)) return known;
            var b = new SolidColorBrush(Color.FromArgb((byte)(id >> 24), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            b.Freeze();
            if (Brushes_.Count >= Most) Brushes_.Clear();
            return Brushes_[id] = b;
        }
        public static Pen P(int rgb, double w, double opacity = 1)
        {
            long id = (long)(w * 100) << 32 | (long)(opacity * 255 + 0.5) << 24 | (uint)(rgb & 0xFFFFFF); Pen known;
            if (Pens.TryGetValue(id, out known)) return known;
            var p = new Pen(B(rgb, opacity), w); p.Freeze();
            if (Pens.Count >= Most) Pens.Clear();
            return Pens[id] = p;
        }
        public static FormattedText T(string s, double size, Brush b)
        {
#pragma warning disable 618
            return new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, b);
#pragma warning restore 618
        }
    }

    /// <summary>One fan curve: drag points, double-click to add, right-click to remove.</summary>
    public class CurveEditor : FrameworkElement
    {
        const double L = 34, R = 10, Top = 10, Bottom = 22;
        List<CurvePoint> _p = new List<CurvePoint>();
        int _drag = -1, _hover = -1;
        List<CurvePoint> _from;     // the curve it is changing from
        static readonly DependencyProperty MorphProperty = DependencyProperty.Register("Morph", typeof(double), typeof(CurveEditor), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
        static readonly DependencyProperty LiveProperty = DependencyProperty.Register("Live", typeof(double), typeof(CurveEditor), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        static readonly DependencyProperty GlowProperty = DependencyProperty.Register("Glow", typeof(double), typeof(CurveEditor), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        int _glowAt = -1;           // the point with the label, also while it fades out
        Point _free;                // the dragged point exactly under the mouse; the saved one uses whole numbers
        public int Color = 0x4FB3FF;
        public int Limit = 95;
        public string Title = "";
        public int LiveTemp { set { if ((double)GetValue(LiveProperty) == 0) { BeginAnimation(LiveProperty, null); SetValue(LiveProperty, (double)value); } else Motion.To(this, LiveProperty, value, 700); } }
        public bool Active;
        public event Action Edited;

        public List<CurvePoint> Points { get { return _p; } 
            set
            {
                var old = _p; _p = Curve.Clean(value); if (_glowAt >= _p.Count) { _hover = _glowAt = -1; }
                if (Motion.On && old.Count > 0 && !old.Select(p => p.T * 1000 + p.B).SequenceEqual(_p.Select(p => p.T * 1000 + p.B)))
                {
                    _from = old; BeginAnimation(MorphProperty, null); SetValue(MorphProperty, 0.0); Motion.To(this, MorphProperty, 1, 260);
                }
                InvalidateVisual();
            }
        }

        void Focus_(int i)
        {
            if (i < 0) { Motion.To(this, GlowProperty, 0, 200); return; }
            if (_glowAt != i) { _glowAt = i; BeginAnimation(GlowProperty, null); SetValue(GlowProperty, 0.0); }
            Motion.To(this, GlowProperty, 1, 160);
        }

        Point At(int i) { return i == _drag ? _free : new Point(_p[i].T, _p[i].B); }

        static double Eval(IList<Point> p, double t)
        {
            if (t <= p[0].X) return p[0].Y;
            for (int i = 1; i < p.Count; i++) if (t <= p[i].X) return p[i].X == p[i - 1].X ? p[i].Y : p[i - 1].Y + (p[i].Y - p[i - 1].Y) * (t - p[i - 1].X) / (p[i].X - p[i - 1].X);
            return p[p.Count - 1].Y;
        }

        double X(double t) { return L + (t - Curve.MinT) / (Curve.MaxT - Curve.MinT) * (ActualWidth - L - R); }
        double Y(double b) { return Top + (100 - b) / 100 * (ActualHeight - Top - Bottom); }
        double T(double x) { return Curve.MinT + (x - L) / (ActualWidth - L - R) * (Curve.MaxT - Curve.MinT); }
        double Bo(double y) { return 100 - (y - Top) / (ActualHeight - Top - Bottom) * 100; }

        protected override void OnRender(DrawingContext d)
        {
            if (ActualWidth < 80 || ActualHeight < 60 || _p.Count == 0) return;
            d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
            Brush text = Draw.B(0x9A9FA9);
            Pen grid = Draw.P(0x26282E, 1);
            double morph = _from == null ? 1 : (double)GetValue(MorphProperty), live = (double)GetValue(LiveProperty);
            if (morph >= 1) _from = null;
            var now = Enumerable.Range(0, _p.Count).Select(At).ToList(); var was = _from == null ? null : _from.Select(p => new Point(p.T, p.B)).ToList();
            Func<double, double> eval = v => was == null ? Eval(now, v) : Eval(was, v) * (1 - morph) + Eval(now, v) * morph;
            for (int b = 0; b <= 100; b += 50)
            {
                d.DrawLine(grid, new Point(L, Y(b)), new Point(ActualWidth - R, Y(b)));
                var t = Draw.T(b + "%", 11, text); d.DrawText(t, new Point(L - 6 - t.Width, Y(b) - t.Height / 2));
            }
            for (int c = 30; c <= 100; c += 10)
            {
                var t = Draw.T(c + "°", 11, text);
                d.DrawText(t, new Point(Math.Min(X(c) - t.Width / 2, ActualWidth - t.Width), ActualHeight - Bottom + 5));
            }
            d.DrawRectangle(Draw.B(0xFF5A4F, 0.10), null, new Rect(X(Limit), Top, X(100) - X(Limit), Y(0) - Top));

            var shape = new List<Point> { new Point(X(Curve.MinT), Y(eval(Curve.MinT))) };
            if (_from != null) for (int v = Curve.MinT + 1; v < Curve.MaxT; v++) shape.Add(new Point(X(v), Y(eval(v))));
            else shape.AddRange(now.Select(p => new Point(X(p.X), Y(p.Y))));
            shape.Add(new Point(X(Curve.MaxT), Y(eval(Curve.MaxT))));
            StreamGeometry line = new StreamGeometry(), area = new StreamGeometry();
            using (var g = line.Open()) { g.BeginFigure(shape[0], false, false); g.PolyLineTo(shape.Skip(1).ToList(), true, true); }
            using (var g = area.Open()) { g.BeginFigure(new Point(L, Y(0)), true, true); g.PolyLineTo(shape, false, false); g.LineTo(new Point(X(Curve.MaxT), Y(0)), false, false); }
            line.Freeze(); area.Freeze();
            double strong = Active ? 1 : 0.55;
            Color full = ((SolidColorBrush)Draw.B(Color)).Color;
            var fill = new LinearGradientBrush(System.Windows.Media.Color.FromArgb((byte)(70 * strong), full.R, full.G, full.B), System.Windows.Media.Color.FromArgb(0, full.R, full.G, full.B), 90);
            fill.Freeze();
            d.DrawGeometry(fill, null, area);
            d.DrawGeometry(null, Draw.P(Color, 2, strong), line);
            d.DrawText(Draw.T(Ui.T(Title), 12, Draw.B(Color)), new Point(L + 8, Top + 5));
            double glow = (double)GetValue(GlowProperty); int focus = glow > 0.01 && _glowAt < _p.Count ? _glowAt : -1;
            for (int i = 0; i < _p.Count; i++)
            {
                var at = new Point(X(now[i].X), Y(now[i].Y)); double g = i == focus ? glow : 0;
                if (g > 0) d.DrawEllipse(Draw.B(Color, 0.25 * g), null, at, 5 + 8 * g, 5 + 8 * g);
                d.DrawEllipse(Draw.B(Effects.Mix(0x17181C, 0xFFFFFF, g), morph), Draw.P(Color, 2, strong * morph), at, 5 + g, 5 + g);
            }

            if (live >= Curve.MinT)
            {
                double x = X(Math.Min(100, live));
                d.DrawLine(Draw.P(0xF1F2F4, 1, 0.35), new Point(x, Top), new Point(x, Y(0)));
                if (Active) { var at = new Point(x, Y(eval(live))); d.DrawEllipse(Draw.B(0xFFFFFF, 0.2), null, at, 9, 9); d.DrawEllipse(Draw.B(0xFFFFFF), null, at, 4, 4); }
            }
            if (focus >= 0)
            {
                d.PushOpacity(glow);
                var t = Draw.T(_p[focus].T + " °C · " + _p[focus].B + "%", 12, Draw.B(0xFFFFFF));
                double tx = Math.Max(L + 8, Math.Min(ActualWidth - R - t.Width - 8, X(now[focus].X) - t.Width / 2));
                double ty = Y(now[focus].Y) - t.Height - 17; if (ty < 0) ty = Y(now[focus].Y) + 17;
                d.DrawRoundedRectangle(Draw.B(0x2A2D33), null, new Rect(tx - 8, ty - 3, t.Width + 16, t.Height + 6), 6, 6);
                d.DrawText(t, new Point(tx, ty)); d.Pop();
            }
        }

        int Hit(Point m)
        {
            int best = -1; double min = 14;
            for (int i = 0; i < _p.Count; i++)
            {
                double dist = (new Point(X(_p[i].T), Y(_p[i].B)) - m).Length;
                if (dist < min) { min = dist; best = i; }
            }
            return best;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Point m = e.GetPosition(this);
            int hit = Hit(m);
            if (hit < 0 && e.ClickCount == 2 && _p.Count < 10)
            {
                var n = new CurvePoint((int)Math.Round(Math.Max(Curve.MinT, Math.Min(Curve.MaxT, T(m.X)))), (int)Math.Round(Math.Max(0, Math.Min(100, Bo(m.Y)))));
                int at = _p.Count(p => p.T < n.T);
                _p.Insert(at, n); hit = at; Clamp(at, n.T, n.B);
            }
            if (hit >= 0) { _free = new Point(_p[hit].T, _p[hit].B); _drag = hit; Focus_(hit); CaptureMouse(); InvalidateVisual(); }
        }

        void Clamp(int i, double t, double b)
        {
            int loT = i > 0 ? _p[i - 1].T + 1 : Curve.MinT, hiT = i < _p.Count - 1 ? _p[i + 1].T - 1 : Curve.MaxT;
            int loB = i > 0 ? _p[i - 1].B : 0, hiB = i < _p.Count - 1 ? _p[i + 1].B : 100;
            _free = new Point(hiT < loT ? _p[i].T : Math.Max(loT, Math.Min(hiT, t)), Math.Max(loB, Math.Min(hiB, b)));
            _p[i].T = (int)Math.Round(_free.X); _p[i].B = (int)Math.Round(_free.Y);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Point m = e.GetPosition(this);
            int over = Hit(m);
            Cursor = _drag >= 0 || over >= 0 ? Cursors.Hand : Cursors.Arrow;
            if (_drag < 0) { if (over != _hover) { _hover = over; Focus_(over); } return; }
            Clamp(_drag, T(m.X), Bo(m.Y));
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e) { if (_hover >= 0) { _hover = -1; if (_drag < 0) Focus_(-1); } }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); }
        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            if (_drag < 0) return;
            _drag = -1; if (!IsMouseOver) Focus_(-1); InvalidateVisual();
            if (Edited != null) Edited();
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            int hit = Hit(e.GetPosition(this));
            if (hit < 0 || _p.Count <= 2) return;
            _p.RemoveAt(hit); _hover = _glowAt = -1; InvalidateVisual();
            if (Edited != null) Edited();
        }
    }

    /// <summary>The laptop's keyboard, painted like the real one. Click or drag to color keys.</summary>
    public class KeyboardView : FrameworkElement
    {
        int[] _colors = new int[Layout.Keys.Count];
        readonly List<GlyphRun>[] _text = new List<GlyphRun>[Layout.Keys.Count];
        Size _textFor;
        Key _last, _over;
        public bool Dim;
        /// <summary>Only the lights, without letters. A click is for the owner.</summary>
        public bool Plain;
        IntPtr _language;
        double _shine = 1;
        public event Action<Key> Painted;
        public event Action PaintDone;

        /// <summary>One color per key, in Layout.Keys order.</summary>
        public void SetColors(int[] c)
        {
            if (!Motion.On || !Motion.Rich || !IsVisible || c.Length != _colors.Length) { _was = null; _colors = c; BeginAnimation(BlendProperty, null); InvalidateVisual(); return; }
            _was = Now(); _colors = c; Motion.Blend(this, BlendProperty, 50, 40); // the keyboard gets 20 frames a second; the screen adds one in between
        }

        int[] _was;
        static readonly DependencyProperty BlendProperty = DependencyProperty.Register("Blend", typeof(double), typeof(KeyboardView), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
        int[] Now()
        {
            double b = _was == null ? 1 : (double)GetValue(BlendProperty); if (b >= 0.99) return _colors;
            var c = new int[_colors.Length]; for (int i = 0; i < c.Length; i++) c[i] = _was[i] == _colors[i] ? _colors[i] : Effects.Mix(_was[i], _colors[i], b); return c;
        }

        /// <summary>How bright the real keys look, 0 to 1.</summary>
        public double Shine { get { return _shine; } set { if (value == _shine) return; _shine = value; InvalidateVisual(); } }

        /// <summary>Draws the letters of this Windows input language.</summary>
        public void SetLanguage(IntPtr language)
        {
            if (language == IntPtr.Zero || language == _language) return;
            _language = language; _textFor = new Size(); InvalidateVisual();
        }

        Rect Area(Key k)
        {
            // Keys keep a natural shape: at most as tall as wide, centered.
            double u = Math.Min(ActualWidth / Layout.Width, ActualHeight / Layout.Height * 1.35), h = Math.Min(ActualHeight / Layout.Height, u * 1.05);
            double left = (ActualWidth - u * Layout.Width) / 2, top = (ActualHeight - h * Layout.Height) / 2;
            return new Rect(left + k.X * u + 2, top + k.Y * h + 2, k.W * u - 4, Math.Max(4, k.H * h - 4));
        }

        protected override void OnRender(DrawingContext d)
        {
            if (ActualWidth < 100 || ActualHeight < 60) return;
            d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
            Brush cap = Draw.B(0x0F1012);
            // Light that spills from the keys onto the case.
            // Rounded a little, so smooth animations keep using the same brushes. Only on screen: the keyboard gets the exact colors.
            int[] colors = Now(); var seen = new int[colors.Length];
            for (int i = 0; i < seen.Length; i++) { int c = _shine == 1 ? colors[i] : Effects.Mix(0, colors[i], _shine); seen[i] = c == 0 ? 0 : c & 0xF8F8F8 | (c >> 5 & 0x070707); }
            if (!Dim) for (int i = 0; i < Layout.Keys.Count; i++)
                if (seen[i] != 0) { Rect g = Area(Layout.Keys[i]); g.Inflate(5, 5); d.DrawRoundedRectangle(Draw.B(seen[i], 0.13), null, g, 9, 9); }
            if (_textFor != RenderSize) { Array.Clear(_text, 0, _text.Length); _textFor = RenderSize; }
            for (int i = 0; i < Layout.Keys.Count; i++)
            {
                Key k = Layout.Keys[i];
                int c = seen[i];
                Rect r = Area(k);
                double o = Dim ? 0.35 : 1;
                d.DrawRoundedRectangle(cap, null, r, 7, 7);
                bool lit = c != 0;
                d.DrawRoundedRectangle(lit ? Draw.B(c, (k == _over ? 0.5 : 0.3) * o) : k == _over ? Draw.B(0x2A2D33) : null, lit ? Draw.P(c, 1.5, 0.9 * o) : Draw.P(0x2C2F36, 1), new Rect(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), 6, 6);
                if (Plain) continue;
                // Text layout is the slow part, so the finished letters are kept and only their color changes.
                if (_text[i] == null)
                {
                    double size = Math.Min(k.Label.Length > 2 ? 11 : 13, r.Height * 0.7);
                    var t = Draw.T(Ui.T(KeyNames.Of(k, _language)), size, Brushes.White);
                    if (t.Width > r.Width - 4) t.SetFontSize(size * (r.Width - 4) / t.Width);
                    var g = new DrawingGroup(); using (var dc = g.Open()) dc.DrawText(t, new Point(r.X + (r.Width - t.Width) / 2, r.Y + (r.Height - t.Height) / 2));
                    Collect(g, _text[i] = new List<GlyphRun>());
                }
                Brush ink = Draw.B(lit ? Lighten(c) : 0x8F949E, o);
                foreach (GlyphRun run in _text[i]) d.DrawGlyphRun(ink, run);
            }
        }

        static void Collect(DrawingGroup g, List<GlyphRun> to)
        {
            foreach (Drawing one in g.Children)
            {
                var group = one as DrawingGroup; if (group != null) Collect(group, to);
                var glyphs = one as GlyphRunDrawing; if (glyphs != null) to.Add(glyphs.GlyphRun);
            }
        }
        // Dark blues would be unreadable as text on a dark key.
        static int Lighten(int c)
        {
            int r = c >> 16 & 255, g = c >> 8 & 255, b = c & 255;
            return (r + (255 - r) / 2) << 16 | (g + (255 - g) / 2) << 8 | (b + (255 - b) / 2);
        }

        Key At(Point m) { return Layout.Keys.FirstOrDefault(k => Area(k).Contains(m)); }

        void Paint(Point m)
        {
            Key k = At(m);
            if (k == null || k == _last) return;
            _last = k;
            if (Painted != null) Painted(k);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { if (Plain) return; _last = null; CaptureMouse(); Paint(e.GetPosition(this)); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (Plain) return;
            Key over = At(e.GetPosition(this));
            Cursor = over != null ? Cursors.Hand : Cursors.Arrow;
            if (over != _over) { _over = over; InvalidateVisual(); }
            if (IsMouseCaptured) Paint(e.GetPosition(this));
        }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); }
        protected override void OnMouseLeave(MouseEventArgs e) { if (_over != null) { _over = null; InvalidateVisual(); } }
        protected override void OnLostMouseCapture(MouseEventArgs e) { if (_last != null) { _last = null; if (PaintDone != null) PaintDone(); } }
    }

    /// <summary>A thin line with the colors of the keyboard, left to right.</summary>
    public class LightStrip : FrameworkElement
    {
        int[] _c = { 0x3A3E46 };
        public void Show(int[] keys, double shine)
        {
            const int n = 8; var sum = new double[n, 4];
            for (int i = 0; i < keys.Length && i < Layout.Keys.Count; i++)
            {
                Key k = Layout.Keys[i]; int at = Math.Min(n - 1, (int)((k.X + k.W / 2) / Layout.Width * n)), c = keys[i];
                double w = 1 + Math.Max(c >> 16 & 255, Math.Max(c >> 8 & 255, c & 255));
                sum[at, 0] += (c >> 16 & 255) * w; sum[at, 1] += (c >> 8 & 255) * w; sum[at, 2] += (c & 255) * w; sum[at, 3] += w;
            }
            var to = new int[n];
            for (int i = 0; i < n; i++) to[i] = sum[i, 3] == 0 ? 0 : Effects.Mix(0x26282E, (int)(sum[i, 0] / sum[i, 3]) << 16 | (int)(sum[i, 1] / sum[i, 3]) << 8 | (int)(sum[i, 2] / sum[i, 3]), shine) & 0xF8F8F8;
            if (to.SequenceEqual(_c)) return;
            _c = to; InvalidateVisual();
        }

        protected override void OnRender(DrawingContext d)
        {
            var stops = new GradientStopCollection(); for (int i = 0; i < _c.Length; i++) stops.Add(new GradientStop(((SolidColorBrush)Draw.B(_c[i])).Color, _c.Length == 1 ? 0 : i / (double)(_c.Length - 1)));
            var b = new LinearGradientBrush(stops, 0); b.Freeze();
            d.DrawRoundedRectangle(b, null, new Rect(0, 0, ActualWidth, ActualHeight), ActualHeight / 2, ActualHeight / 2);
        }
    }
}