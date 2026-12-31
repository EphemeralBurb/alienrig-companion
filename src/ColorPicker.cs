using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace M15Control
{
    /// <summary>Small popup: color square, hue bar and hex box. Changes are live.</summary>
    public class ColorPicker
    {
        class Plane : FrameworkElement
        {
            public double H, S = 1, V = 1;
            public event Action Changed;
            bool _hue;
            const double Bar = 14, Gap = 10;
            double SquareH { get { return ActualHeight - Bar - Gap; } }

            protected override void OnRender(DrawingContext d)
            {
                double w = ActualWidth, h = SquareH;
                if (w < 20 || h < 20) return;
                var square = new Rect(0, 0, w, h);
                d.DrawRoundedRectangle(Draw.B(Effects.Hsv(H, 1, 1)), null, square, 6, 6);
                d.DrawRoundedRectangle(new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0), null, square, 6, 6);
                d.DrawRoundedRectangle(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90), null, square, 6, 6);
                var ring = new Pen(Brushes.White, 2);
                d.DrawEllipse(Draw.B(Effects.Hsv(H, S, V)), ring, new Point(S * w, (1 - V) * h), 7, 7);
                var stops = new GradientStopCollection();
                for (int i = 0; i <= 6; i++)
                {
                    int c = Effects.Hsv(i % 6 / 6.0, 1, 1);
                    stops.Add(new GradientStop(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c), i / 6.0));
                }
                d.DrawRoundedRectangle(new LinearGradientBrush(stops, 0), null, new Rect(0, h + Gap, w, Bar), 7, 7);
                d.DrawEllipse(Draw.B(Effects.Hsv(H, 1, 1)), ring, new Point(Math.Max(7, Math.Min(w - 7, H * w)), h + Gap + Bar / 2), 7, 7);
            }

            void Move(Point p)
            {
                double x = Math.Max(0, Math.Min(1, p.X / ActualWidth));
                if (_hue) H = Math.Min(x, 0.9999); else { S = x; V = 1 - Math.Max(0, Math.Min(1, p.Y / SquareH)); }
                InvalidateVisual();
                if (Changed != null) Changed();
            }
            protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Point p = e.GetPosition(this); _hue = p.Y > SquareH + Gap / 2; CaptureMouse(); Move(p); e.Handled = true; }
            protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Move(e.GetPosition(this)); }
            protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); }
        }

        readonly Popup _popup;
        readonly Plane _plane = new Plane { Width = 220, Height = 164 };
        readonly TextBox _hex = new TextBox
        {
            Background = Draw.B(0x14171C), Foreground = Draw.B(0xE8EBEF), CaretBrush = Draw.B(0xE8EBEF), BorderBrush = Draw.B(0x343B45),
            Padding = new Thickness(8, 4, 8, 4), Width = 92, MaxLength = 7, FontFamily = new FontFamily("Consolas"), FontSize = 13
        };
        readonly Border _sample = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 10, 0) };
        Action<int> _pick;
        Action _done;
        bool _typing;

        public FrameworkElement Panel { get; private set; }

        public ColorPicker()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            row.Children.Add(_sample); row.Children.Add(_hex);
            var stack = new StackPanel();
            stack.Children.Add(_plane); stack.Children.Add(row);
            Panel = new Border { Background = Draw.B(0x232830), BorderBrush = Draw.B(0x3A424D), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14), Child = stack };
            _popup = new Popup { Child = Panel, AllowsTransparency = true, StaysOpen = false, Placement = PlacementMode.Top, VerticalOffset = -8 }; _popup.Opened += (s, e) => Motion.Enter(Panel, 0, 8, 180);
            _popup.Closed += (s, e) => { var d = _done; _done = null; _pick = null; if (d != null) d(); };
            _plane.Changed += () => Emit(Effects.Hsv(_plane.H, _plane.S, _plane.V), true);
            _hex.TextChanged += (s, e) =>
            {
                int c;
                if (_typing || !TryHex(_hex.Text, out c)) return;
                Load(c); Emit(c, false);
            };
        }

        public static bool TryHex(string text, out int color)
        {
            text = (text ?? "").Trim().TrimStart('#');
            color = 0;
            return text.Length == 6 && int.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out color);
        }

        void Load(int c)
        {
            double h, s, v; Effects.ToHsv(c, out h, out s, out v);
            if (s > 0 && v > 0) _plane.H = h; // grays keep the hue the user was on
            _plane.S = s; _plane.V = v; _plane.InvalidateVisual();
            _sample.Background = Draw.B(c);
        }

        void Emit(int c, bool writeHex)
        {
            _sample.Background = Draw.B(c);
            if (writeHex) { _typing = true; _hex.Text = "#" + c.ToString("X6"); _typing = false; }
            if (_pick != null) _pick(c);
        }

        public void Show(int color) { Load(color); _typing = true; _hex.Text = "#" + color.ToString("X6"); _typing = false; }

        public void Open(UIElement target, int color, Action<int> pick, Action done)
        {
            _popup.IsOpen = false;
            Show(color);
            _pick = pick; _done = done;
            _popup.PlacementTarget = target;
            _popup.IsOpen = true;
        }
    }
}
