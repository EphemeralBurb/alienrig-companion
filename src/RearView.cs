using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace M15Control
{
    /// <summary>The back of the laptop with the halo and the alienhead in their colors of this moment.</summary>
    public class RearView : FrameworkElement
    {
        int _left, _right, _head;
        public bool HasHalo = true, HasHead = true;
        /// <summary>Only a picture: a click is for the owner.</summary>
        public bool Plain;
        /// <summary>A light was clicked. True = the alienhead.</summary>
        public event Action<bool> Picked;

        // Seen straight from behind and a little from above, lid open, on a desk. 1 unit = 1 mm of an m15 R7 (356 wide, 24 thick).
        const double W = 520, H = 296;
        static readonly Rect Close = new Rect(72, 8, 376, 254);
        public static readonly double Tall = Close.Height / Close.Width;
        Rect View { get { return Plain ? Close : new Rect(0, 0, W, H); } }

        static readonly Rect LidBox = new Rect(84, 14, 352, 202), BaseBox = new Rect(82, 215, 356, 38);
        static readonly Geometry Halo = Shape("M99,229 L421,229 A9.5,9.5 0 0 1 421,248 L99,248 A9.5,9.5 0 0 1 99,229 Z");
        static readonly Geometry Mirror = Shape("M99,261 L421,261 A9.5,9.5 0 0 1 421,280 L99,280 A9.5,9.5 0 0 1 99,261 Z");
        static readonly Geometry Head = Shape("M260,82 C271,82 278,89.5 278,99.5 C278,111 269,122 260,129 C251,122 242,111 242,99.5 C242,89.5 249,82 260,82 Z");
        static readonly Geometry Eyes = Shape("M245.4,100.6 C251.4,101 257,106.2 257.5,114.2 C251,113.4 245.6,108 245.4,100.6 Z M274.6,100.6 C268.6,101 263,106.2 262.5,114.2 C269,113.4 274.4,108 274.6,100.6 Z");
        static readonly Geometry Vents = Comb(), Sheen = Shape("M84,14 L250,14 L150,216 L84,216 Z"), LidShape = Round(LidBox, 9);
        static readonly Brush LidFill = Fade(35, 0x3A3E48, 0, 0x272A31, 0.45, 0x1B1D22, 1), Shelf = Fade(90, 0x14161A, 0, 0x33373F, 0.32, 0x202329, 0.36, 0x16181C, 1), Well = Fade(90, 0x060708, 0, 0x101216, 1);
        static readonly Brush SheenFill = SheenFade();
        static Brush SheenFade() { var b = new LinearGradientBrush(C(0xFFFFFF, 0.055), C(0xFFFFFF, 0.012), 90); b.Freeze(); return b; }
        static readonly Pen LidEdge = Line(Fade(90, 0x6A707C, 0, 0x3A3E47, 0.12, 0x24272D, 1), 1), BaseEdge = Line(Fade(90, 0x24272D, 0, 0x3F444E, 0.4, 0x1D2025, 1), 0.8);
        static readonly Brush Wall = Glow(0x5A6478, 0.16), Shadow = Glow(0x000000, 0.85), Sink = SinkMask();

        static Color C(int rgb, double opacity = 1) { return Color.FromArgb((byte)(opacity * 255), (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); }
        static Brush Fade(double angle, params double[] colorsAndStops)
        {
            var g = new GradientStopCollection(); for (int i = 0; i < colorsAndStops.Length; i += 2) g.Add(new GradientStop(C((int)colorsAndStops[i]), colorsAndStops[i + 1]));
            var b = new LinearGradientBrush(g, angle); b.Freeze(); return b;
        }
        static Pen Line(Brush b, double w) { var p = new Pen(b, w); p.Freeze(); return p; }
        static Geometry Round(Rect r, double radius) { var g = new RectangleGeometry(r, radius, radius); g.Freeze(); return g; }
        static Brush SinkMask() { var b = new LinearGradientBrush(C(0xFFFFFF, 0.34), C(0xFFFFFF, 0), 90); b.Freeze(); return b; }

        /// <summary>Light that falls off softly, like a real lamp, with no visible rim.</summary>
        static Brush Glow(int rgb, double strength)
        {
            var g = new GradientStopCollection(); for (int i = 0; i <= 8; i++) { double x = i / 8.0; g.Add(new GradientStop(C(rgb, strength * Math.Exp(-4.5 * x * x) * (1 - x)), x)); }
            var b = new RadialGradientBrush(g); b.Freeze(); return b;
        }

        /// <summary>The honeycomb grilles on both sides of the ports.</summary>
        static Geometry Comb()
        {
            var g = new StreamGeometry();
            using (var x = g.Open())
                foreach (double from in new[] { 103.0, 322 })
                    for (int row = 0; row < 4; row++)
                        for (int i = 0; i < (row % 2 == 0 ? 25 : 24); i++)
                        {
                            double cx = from + i * 3.9 + (row % 2) * 1.95, cy = 233.4 + row * 3.4;
                            for (int k = 0; k < 6; k++)
                            {
                                var p = new Point(cx + 1.6 * Math.Sin(k * Math.PI / 3), cy + 1.6 * Math.Cos(k * Math.PI / 3));
                                if (k == 0) x.BeginFigure(p, true, true); else x.LineTo(p, false, false);
                            }
                        }
            g.Freeze(); return g;
        }
        static Geometry Shape(string s) { var g = Geometry.Parse(s); g.Freeze(); return g; }

        public void SetColors(int left, int right, int head)
        {
            var to = new[] { left & 0xFCFCFC, right & 0xFCFCFC, head & 0xFCFCFC };
            if (to.SequenceEqual(_to)) return;
            Now(); _from = new[] { _left, _right, _head }; _to = to;
            if (!Motion.On || !IsVisible) { _from = to; BeginAnimation(BlendProperty, null); InvalidateVisual(); return; }
            // A switch fades; a moving color only needs the frames in between.
            bool far = Enumerable.Range(0, 3).Any(i => Math.Abs((to[i] >> 16 & 255) - (_from[i] >> 16 & 255)) + Math.Abs((to[i] >> 8 & 255) - (_from[i] >> 8 & 255)) + Math.Abs((to[i] & 255) - (_from[i] & 255)) > 120);
            if (far || !Plain && Motion.Rich) Motion.Blend(this, BlendProperty, far ? 180 : 60, 40); else { _from = to; BeginAnimation(BlendProperty, null); InvalidateVisual(); }
        }

        int[] _from = new int[3], _to = new int[3];
        static readonly DependencyProperty BlendProperty = DependencyProperty.Register("Blend", typeof(double), typeof(RearView), new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));
        static readonly DependencyProperty HaloOverProperty = DependencyProperty.Register("HaloOver", typeof(double), typeof(RearView), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        static readonly DependencyProperty HeadOverProperty = DependencyProperty.Register("HeadOver", typeof(double), typeof(RearView), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
        bool? _over;

        /// <summary>The colors on screen at this moment.</summary>
        void Now() { double b = (double)GetValue(BlendProperty); _left = Effects.Mix(_from[0], _to[0], b); _right = Effects.Mix(_from[1], _to[1], b); _head = Effects.Mix(_from[2], _to[2], b); }

        void Over(bool? at)
        {
            if (at == _over) return; _over = at; Cursor = at != null ? Cursors.Hand : Cursors.Arrow;
            Motion.To(this, HaloOverProperty, at == false ? 1 : 0, 180); Motion.To(this, HeadOverProperty, at == true ? 1 : 0, 180);
        }

        double Scale { get { return Math.Min(ActualWidth / View.Width, ActualHeight / View.Height); } }
        Point Origin { get { double s = Scale; return new Point((ActualWidth - View.Width * s) / 2 - View.X * s, (ActualHeight - View.Height * s) / 2 - View.Y * s); } }
        Point Inside(Point p) { double s = Scale; Point o = Origin; return new Point((p.X - o.X) / s, (p.Y - o.Y) / s); }
        protected override Size MeasureOverride(Size room)
        {
            double vw = View.Width, vh = View.Height, w = double.IsInfinity(room.Width) ? vw : room.Width, h = double.IsInfinity(room.Height) ? w * vh / vw : room.Height;
            return new Size(Math.Min(w, h * vw / vh), Math.Min(h, w * vh / vw));
        }
        protected override void OnRender(DrawingContext d)
        {
            double s = Scale; if (s <= 0.05) return; Now(); d.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight))); double haloOver = (double)GetValue(HaloOverProperty), headOver = (double)GetValue(HeadOverProperty);
            d.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
            d.PushTransform(new TranslateTransform(Origin.X, Origin.Y)); d.PushTransform(new ScaleTransform(s, s));
            bool halo = HasHalo && (_left | _right) != 0, head = HasHead && _head != 0;

            // The room: a little light on the wall, the shadow on the desk and the halo's light in it
            if (!Plain) d.DrawEllipse(Wall, null, new Point(260, 120), 300, 170);
            d.DrawEllipse(Shadow, null, new Point(260, 255), 215, 9);
            if (halo)
            {
                if (_left == _right) d.DrawEllipse(Glow(_left, 0.42), null, new Point(260, 258), 270, 34);
                else { d.DrawEllipse(Glow(_left, 0.42), null, new Point(170, 258), 190, 34); d.DrawEllipse(Glow(_right, 0.42), null, new Point(350, 258), 190, 34); }
                if (!Plain)
                {
                    d.PushOpacityMask(Sink); d.DrawGeometry(null, new Pen(Ring(0.35), 7), Mirror); d.DrawGeometry(null, new Pen(Ring(1), 2.4), Mirror); d.Pop();
                }
            }

            // Lid
            d.DrawRectangle(Draw.B(0x08090A), null, new Rect(116, 212, 288, 8));
            d.DrawGeometry(LidFill, null, LidShape);
            d.PushClip(LidShape); d.DrawGeometry(SheenFill, null, Sheen);
            if (head) d.DrawEllipse(Glow(_head, 0.62), null, new Point(260, 105), 74, 74);
            d.Pop();
            d.DrawGeometry(null, LidEdge, LidShape);

            // Base: the shelf behind the hinge, the back with its grilles and ports, and the feet
            foreach (double x in new[] { 112.0, 372 }) d.DrawRoundedRectangle(Draw.B(0x050506), null, new Rect(x, 250, 36, 5), 1.5, 1.5);
            d.DrawRoundedRectangle(Shelf, BaseEdge, BaseBox, 12, 12);
            d.DrawGeometry(Well, null, Halo); if (halo) d.DrawGeometry(Ring(0.10), null, Halo);
            d.DrawGeometry(Draw.B(0x2B2F36), null, Vents);
            Pen rim = Draw.P(0x565C68, 0.6); Brush hole = Draw.B(0x020203);
            d.DrawRoundedRectangle(hole, rim, new Rect(212, 235.6, 15, 5.8), 1, 1);                    // HDMI
            d.DrawRoundedRectangle(hole, rim, new Rect(234, 235.4, 14, 6.2), 0.8, 0.8);                // USB-A
            d.DrawRoundedRectangle(Draw.B(0x3A3F49), null, new Rect(236, 237.6, 10, 1.5), 0.3, 0.3);
            d.DrawRoundedRectangle(hole, rim, new Rect(255, 236.9, 9.4, 3.4), 1.7, 1.7);               // USB-C
            d.DrawRoundedRectangle(hole, rim, new Rect(272, 236.2, 9, 4.8), 0.9, 0.9);                 // Mini DisplayPort
            d.DrawEllipse(hole, rim, new Point(296, 238.5), 4, 4); d.DrawEllipse(Draw.B(0x565C68), null, new Point(296, 238.5), 0.9, 0.9); // power

            if (HasHalo)
            {
                if (halo)
                {
                    for (int i = 9; i > 0; i--) d.DrawGeometry(null, new Pen(Ring(0.045), 2 + i * i * 0.28), Halo);
                    d.DrawGeometry(null, new Pen(Ring(1), Plain ? 4.4 : 2.8), Halo);
                    d.DrawGeometry(null, Draw.P(0xFFFFFF, Plain ? 1.4 : 1, 0.5), Halo);
                }
                else d.DrawGeometry(null, Draw.P(0x474C56, Plain ? 3 : 2.2), Halo);
                if (haloOver > 0) d.DrawGeometry(null, Draw.P(0xFFFFFF, 3, 0.35 * haloOver), Halo);
            }
            if (HasHead)
            {
                if (head)
                {
                    for (int i = 4; i > 0; i--) d.DrawGeometry(null, Draw.P(_head, i * 2.4, 0.09), Head);
                    var lamp = new RadialGradientBrush(C(Effects.Mix(_head, 0xFFFFFF, 0.38)), C(_head)); lamp.Freeze(); d.DrawGeometry(lamp, null, Head);
                }
                else d.DrawGeometry(Draw.B(0x565C68), null, Head);
                if (headOver > 0) d.DrawGeometry(Draw.B(0xFFFFFF, 0.22 * headOver), null, Head);
                d.DrawGeometry(Draw.B(head ? Effects.Mix(0x101216, _head, 0.10) : 0x1C1E23), null, Eyes);
            }            d.Pop(); d.Pop(); d.Pop();
        }

        Brush Ring(double opacity)
        {
            if (_left == _right) return Draw.B(_left, opacity);
            var b = new LinearGradientBrush(((SolidColorBrush)Draw.B(_left)).Color, ((SolidColorBrush)Draw.B(_right)).Color, 0) { Opacity = opacity };
            b.Freeze(); return b;
        }

        /// <summary>True = alienhead, false = halo, null = neither.</summary>
        bool? At(Point p)
        {
            p = Inside(p);
            if (HasHead && new Rect(225, 72, 70, 68).Contains(p)) return true;
            if (HasHalo && new Rect(82, 218, 356, 42).Contains(p)) return false;
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e) { if (!Plain) Over(At(e.GetPosition(this))); }
        protected override void OnMouseLeave(MouseEventArgs e) { if (!Plain) Over(null); }
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (Plain) return; bool? at = At(e.GetPosition(this)); if (at != null && Picked != null) Picked(at.Value); }
    }

    /// <summary>The temperatures of the last minutes. Kept only in memory.</summary>
    public class HistoryView : FrameworkElement
    {
        public const int Minutes = 10;
        class Point_ { public DateTime At; public int Cpu, Gpu; }
        static readonly List<Point_> All = new List<Point_>();
        /// <summary>With numbers on the left and vertical room for them.</summary>
        public bool Big;

        public static void Add(DateTime at, int cpu, int gpu)
        {
            All.Add(new Point_ { At = at, Cpu = cpu, Gpu = gpu });
            int old = All.FindIndex(p => p.At > at.AddMinutes(-Minutes)); if (old > 1) All.RemoveRange(0, old - 1);
        }

        protected override void OnRender(DrawingContext d)
        {
            double left = Big ? 38 : 0, w = ActualWidth - left, h = ActualHeight - 8;
            if (w < 40 || h < 20) return;
            Func<double, double> y = t => 4 + h * (1 - Math.Max(0, Math.Min(1, (t - 30) / 70)));
            foreach (int t in Big ? new[] { 40, 60, 80, 100 } : new[] { 40, 70, 100 })
            {
                d.DrawLine(Draw.P(0x2A2D33, 1), new Point(left, y(t)), new Point(ActualWidth, y(t)));
                if (Big) { var s = Draw.T(t + "°", 12, Draw.B(0x9A9FA9)); d.DrawText(s, new Point(0, y(t) - s.Height / 2)); }
            }
            if (All.Count < 2) return;
            DateTime end = All[All.Count - 1].At;
            d.PushClip(new RectangleGeometry(new Rect(left, 0, w, ActualHeight)));
            foreach (bool gpu in new[] { true, false })
            {
                var g = new StreamGeometry(); bool first = true;
                using (var x = g.Open()) foreach (var p in All)
                {
                    var at = new Point(left + w * (1 - (end - p.At).TotalMinutes / Minutes), y(gpu ? p.Gpu : p.Cpu));
                    if (first) x.BeginFigure(at, false, false); else x.LineTo(at, true, true); first = false;
                }
                g.Freeze(); d.DrawGeometry(null, Draw.P(gpu ? 0xFFA24F : 0x4FB3FF, Big ? 2 : 1.5), g);
            }
            d.Pop();
        }
    }
}
