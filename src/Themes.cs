using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace M15Control
{
    /// <summary>One click for the keys, the halo and the alienhead together.</summary>
    public sealed class Theme
    {
        public string Name, Style; public int[] Colors; public string HaloMode = RearLight.Color_, HeadMode = RearLight.Color_; public int Halo, Head;

        public static readonly Theme[] All =
        {
            new Theme { Name = "Abyss", Style = "wave", Colors = new[] { 0x00E5FF, 0x2060FF, 0x001840 }, Halo = 0x2060FF, Head = 0x00E5FF },
            new Theme { Name = "Crimson", Style = "scanner", Colors = new[] { 0x240000, 0xFF1008 }, HaloMode = RearLight.Breathing, Halo = 0xFF1008, Head = 0xFF1008 },
            new Theme { Name = "Toxic", Style = "rain", Colors = new[] { 0x001A08, 0x20E040 }, Halo = 0x20E040, Head = 0x20E040 },
            new Theme { Name = "Sunset", Style = "gradient", Colors = new[] { 0xFF2060, 0xFF8000, 0xFFD000 }, Halo = 0xFF6000, Head = 0xFF2060 },
            new Theme { Name = "Violet", Style = "wave", Colors = new[] { 0x8000FF, 0xFF20A0, 0x3000A0 }, Halo = 0x8000FF, Head = 0xFF20A0 },
            new Theme { Name = "Ice", Style = "twinkle", Colors = new[] { 0x0A2A50, 0xFFFFFF, 0x80D8FF }, Halo = 0x80D8FF, Head = 0xFFFFFF },
            new Theme { Name = "Rainbow", Style = "rainbow", Colors = new int[0], HaloMode = RearLight.Cycle, HeadMode = RearLight.Cycle },
            new Theme { Name = "Focus", Style = "solid", Colors = new[] { 0xFFC890 }, HaloMode = RearLight.Off, HeadMode = RearLight.Off },
        };

        int[] Shown { get { return Colors.Length > 0 ? Colors : new[] { 0xFF2010, 0xFFD000, 0x20E040, 0x00E5FF, 0x8000FF }; } }

        /// <summary>Returns what brings back the lights as they were.</summary>
        public System.Action Use(Settings s)
        {
            string mode = s.LightMode; var was = s.Light(Style).Copy(); var halo = s.Halo.Copy(); var head = s.Head.Copy(); bool on = s.RearOn;
            var p = s.Light(Style); if (Colors.Length > 0) p.Colors = (int[])Colors.Clone(); s.LightMode = Style;
            Set(s.Halo, HaloMode, Halo); Set(s.Head, HeadMode, Head); s.RearOn = true;
            return () => { var q = s.Light(Style); q.Colors = was.Colors; q.Speed = was.Speed; q.Reverse = was.Reverse; s.LightMode = mode; s.Halo.Take(halo); s.Head.Take(head); s.RearOn = on; };
        }
        static void Set(RearLight l, string mode, int color) { l.Mode = mode; if (mode == RearLight.Color_ || mode == RearLight.Breathing) l.Color = color; }

        /// <summary>A tile: the colors of the keys above, the halo as a line below them, and the name.</summary>
        public Button Tile()
        {
            var c = Shown; var stops = new GradientStopCollection(c.Select((x, i) => new GradientStop(Color.FromRgb((byte)(x >> 16), (byte)(x >> 8), (byte)x), c.Length == 1 ? 0 : i / (double)(c.Length - 1))));
            var keys = new Border { Height = 22, CornerRadius = new CornerRadius(5, 5, 2, 2), Background = new LinearGradientBrush(stops, 0) };
            var halo = new Border { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 3, 0, 6), Background = HaloMode == RearLight.Off ? Draw.B(0x3A3E46) : HaloMode == RearLight.Cycle ? keys.Background : Draw.B(Halo) };
            var box = new StackPanel { Children = { keys, halo, new TextBlock { Text = Ui.T(Name), HorizontalAlignment = HorizontalAlignment.Center } } };
            var b = new Button { Content = box, Margin = new Thickness(0, 0, 8, 0) }; b.SetResourceReference(FrameworkElement.StyleProperty, "Flat"); b.SizeChanged += (s, e) => box.Width = System.Math.Max(20, b.ActualWidth - 27);
            System.Windows.Automation.AutomationProperties.SetName(b, Name); return b;
        }
    }
}
