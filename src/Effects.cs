using System;
using System.Collections.Generic;
using System.Linq;

namespace M15Control
{
    /// <summary>What the user can change in a lighting preset. Saved per preset.</summary>
    public class LightParams
    {
        public string Id { get; set; }
        public int[] Colors { get; set; }
        public int Speed { get; set; }      // 1-100
        public bool Reverse { get; set; }

        public LightParams Copy() { return new LightParams { Id = Id, Colors = (int[])Colors.Clone(), Speed = Speed, Reverse = Reverse }; }
    }

    /// <summary>What the reactive presets know about typing. Lives in memory only and is cleared when the preset changes.</summary>
    public class Reaction
    {
        public class Hit { public Key Key; public double At; public int Seed; }
        public readonly List<Hit> Hits = new List<Hit>();               // still visible, oldest first
        public readonly int[] Counts = new int[128];                      // for the heat map
    }

    public class LightPreset
    {
        public string Id, Name;
        public int[] Colors = new int[0];   // defaults
        public int MinColors, MaxColors;
        public bool Animated, Directional;
        public int Speed = 50;
        /// <summary>Color of one key. The second argument is the animation clock, already scaled by speed.</summary>
        public Func<Key, double, int[], double, int> Paint;
        /// <summary>For reactive presets, instead of Paint.</summary>
        public Func<Key, double, int[], Reaction, int> React;
        public double Life;             // how long a key press stays visible, on the animation clock
        public bool IdleDrops;          // draws random presses when nobody is typing
        public bool Reactive { get { return React != null; } }
        static readonly Reaction Nothing = new Reaction();

        public LightParams Defaults() { return new LightParams { Id = Id, Colors = (int[])Colors.Clone(), Speed = Speed }; }

        public int[] Frame(double clock, LightParams p, Reaction r = null)
        {
            double dir = p.Reverse ? -1 : 1;
            var f = new int[Layout.Keys.Count];
            for (int i = 0; i < f.Length; i++) f[i] = React != null ? React(Layout.Keys[i], clock, p.Colors, r ?? Nothing) : Paint(Layout.Keys[i], clock, p.Colors, dir);
            return f;
        }
    }

    public static class Effects
    {
        const string Move = "WASD";
        static readonly string[] Near = { "Q", "E", "R", "F", "Shift", "Ctrl", "Space", "Tab", "1", "2", "3", "4", "5" };

        public static readonly LightPreset[] All =
        {
            new LightPreset { Id = "solid", Name = "Solid", Colors = new[] { 0xFFFFFF }, MinColors = 1, MaxColors = 1,
                Paint = (k, t, c, d) => c[0] },
            new LightPreset { Id = "gradient", Name = "Gradient", Colors = new[] { 0x00E5FF, 0x8000FF }, MinColors = 2, MaxColors = 6, Directional = true,
                Paint = (k, t, c, d) => Ramp(c, d > 0 ? X(k) : 1 - X(k)) },
            new LightPreset { Id = "zones", Name = "Zones", Colors = new[] { 0xFF2010, 0xFFD000, 0x00E5FF, 0x8000FF }, MinColors = 2, MaxColors = 6, Directional = true,
                Paint = (k, t, c, d) => c[(int)((d > 0 ? X(k) : 1 - X(k)) * c.Length * 0.9999)] },
            new LightPreset { Id = "rows", Name = "Rows", Colors = new[] { 0xFF20A0, 0xFF8000, 0x20E040, 0x2060FF }, MinColors = 2, MaxColors = 6, Directional = true,
                Paint = (k, t, c, d) => Ramp(c, (d > 0 ? k.Y : 5 - k.Y) / 5) },
            new LightPreset { Id = "gaming", Name = "Gaming", Colors = new[] { 0xFF2010, 0xFF8000, 0x001830 }, MinColors = 3, MaxColors = 3,
                Paint = (k, t, c, d) => k.Label.Length == 1 && Move.Contains(k.Label) ? c[0] : Near.Contains(k.Label) && k.X < 9 ? c[1] : c[2] },

            new LightPreset { Id = "groups", Name = "Key Groups", Colors = new[] { 0x00E5FF, 0xFFD000, 0xFF20A0, 0x8000FF }, MinColors = 4, MaxColors = 4,
                Paint = (k, t, c, d) => c[Group(k)] },

            new LightPreset { Id = "rainbow", Name = "Rainbow", Animated = true, Directional = true,
                Paint = (k, t, c, d) => Hue(X(k) * 0.9 + Y(k) * 0.15 - d * t * 0.25) },
            new LightPreset { Id = "wave", Name = "Wave", Colors = new[] { 0x00E5FF, 0x8000FF, 0xFF20A0 }, MinColors = 2, MaxColors = 6, Animated = true, Directional = true,
                Paint = (k, t, c, d) => Loop(c, X(k) * 0.8 + Y(k) * 0.12 - d * t * 0.25) },
            new LightPreset { Id = "breathing", Name = "Breathing", Colors = new[] { 0x00E5FF, 0x8000FF }, MinColors = 1, MaxColors = 6, Animated = true,
                Paint = (k, t, c, d) => { double b = t / 3; return Mix(0, c[(int)(Math.Floor(b) % c.Length)], (1 - Math.Cos(2 * Math.PI * Frac(b))) / 2); } },
            new LightPreset { Id = "cycle", Name = "Color Cycle", Colors = new[] { 0xFF2010, 0xFFD000, 0x20E040, 0x00E5FF, 0x8000FF }, MinColors = 2, MaxColors = 6, Animated = true,
                Paint = (k, t, c, d) => Loop(c, t * 0.08) },
            new LightPreset { Id = "twinkle", Name = "Twinkle", Colors = new[] { 0x040A28, 0xFFFFFF, 0x00E5FF }, MinColors = 2, MaxColors = 6, Animated = true,
                Paint = Twinkle },
            new LightPreset { Id = "fire", Name = "Fire", Colors = new[] { 0x500000, 0xFF2800, 0xFFB000 }, MinColors = 2, MaxColors = 6, Animated = true, Speed = 60,
                Paint = Fire },
            new LightPreset { Id = "scanner", Name = "Scanner", Colors = new[] { 0x140000, 0xFF1008 }, MinColors = 2, MaxColors = 2, Animated = true,
                Paint = (k, t, c, d) => { double p = Math.Abs(Frac(t * 0.3) * 2 - 1), near = Math.Max(0, 1 - Math.Abs(X(k) - p) * 5); return Mix(c[0], c[1], near * near); } },
            new LightPreset { Id = "rain", Name = "Rain", Colors = new[] { 0x000A06, 0x20E040 }, MinColors = 2, MaxColors = 2, Animated = true, Directional = true,
                Paint = Rain },

            new LightPreset { Id = "ripple", Name = "Ripple", Colors = new[] { 0x000C24, 0x00E5FF, 0x3070FF }, MinColors = 2, MaxColors = 6, Animated = true, Life = 2.5, IdleDrops = true,
                React = (k, t, c, r) => Each(k, t, r, c[0], h => Pick(c, h), Ripple) },
            new LightPreset { Id = "rainbowring", Name = "Rainbow Ring", Animated = true, Life = 2,
                React = (k, t, c, r) => Each(k, t, r, 0, h => Hue(Far(k, h) * 0.07 + h.Seed * 0.13), Ring) },
            new LightPreset { Id = "burst", Name = "Burst", Colors = new[] { 0x120018, 0xFF20A0, 0xFF8000, 0x8000FF }, MinColors = 2, MaxColors = 6, Animated = true, Life = 1,
                React = (k, t, c, r) => Each(k, t, r, c[0], h => Pick(c, h), Burst) },
            new LightPreset { Id = "laser", Name = "Laser", Colors = new[] { 0x100000, 0xFF1008, 0xFF8000 }, MinColors = 2, MaxColors = 6, Animated = true, Life = 1.3,
                React = (k, t, c, r) => Each(k, t, r, c[0], h => Pick(c, h), Laser) },
            new LightPreset { Id = "lightning", Name = "Lightning", Colors = new[] { 0x02040E, 0xBFD8FF, 0x8060FF }, MinColors = 2, MaxColors = 6, Animated = true, Life = 0.9,
                React = (k, t, c, r) => Each(k, t, r, c[0], h => Pick(c, h), Lightning) },
            new LightPreset { Id = "afterglow", Name = "Afterglow", Colors = new[] { 0x000000, 0x00E5FF, 0x8000FF, 0xFF20A0 }, MinColors = 2, MaxColors = 6, Animated = true, Life = 1.5,
                React = (k, t, c, r) => Each(k, t, r, c[0], h => Pick(c, h), (key, h, age) => key == h.Key ? 1 - age / 1.5 : 0) },
            new LightPreset { Id = "meter", Name = "Speed Meter", Colors = new[] { 0x040A10, 0x20E040, 0xFFD000, 0xFF2010 }, MinColors = 3, MaxColors = 6, Animated = true, Life = 5,
                React = Meter },
            new LightPreset { Id = "heatmap", Name = "Heat Map", Colors = new[] { 0x000830, 0x00A0FF, 0x20E040, 0xFFD000, 0xFF2010 }, MinColors = 2, MaxColors = 6,
                React = Heat }
        };

        // ---------- reactive ----------

        /// <summary>Paints every visible key press over the background, newest on top.</summary>
        static int Each(Key k, double t, Reaction r, int back, Func<Reaction.Hit, int> color, Func<Key, Reaction.Hit, double, double> level)
        {
            foreach (var h in r.Hits) { double v = level(k, h, t - h.At); if (v > 0.004) back = Mix(back, color(h), v); }
            return back;
        }

        /// <summary>The first color is the background; each press takes the next one.</summary>
        static int Pick(int[] c, Reaction.Hit h) { return c[1 + h.Seed % (c.Length - 1)]; }

        static double Far(Key k, Reaction.Hit h)
        {
            double x = k.X + k.W / 2 - h.Key.X - h.Key.W / 2, y = k.Y - h.Key.Y;
            return Math.Sqrt(x * x + y * y);
        }

        static double Bell(double x) { return Math.Exp(-x * x / 0.9); }

        /// <summary>A drop on a lake: one ring and a weaker one behind it, fading as they spread.</summary>
        static double Ripple(Key k, Reaction.Hit h, double age)
        {
            double far = Far(k, h), front = age * 8;
            double v = Bell(far - front) + (front > 2.6 ? 0.45 * Bell(far - front + 2.6) : 0);
            return v * Math.Exp(-age * 0.8) * Math.Max(0, 1 - age / 2.5);
        }

        static double Ring(Key k, Reaction.Hit h, double age)
        {
            double gap = age * 9 - Far(k, h);
            return gap < 0 ? Math.Max(0, 1 + gap) * (1 - age / 2) : Math.Exp(-gap * 0.45) * (1 - age / 2);
        }

        static double Burst(Key k, Reaction.Hit h, double age)
        {
            double far = Far(k, h), reach = 3.4 * (1 - Math.Exp(-age * 6));
            return Math.Max(0, Math.Min(1, reach - far + 1)) * (1 - far / 5) * (1 - age) * (1 - age);
        }

        static double Laser(Key k, Reaction.Hit h, double age)
        {
            if (k.Y != h.Key.Y) return 0;
            double gap = age * 16 - Math.Abs(k.X + k.W / 2 - h.Key.X - h.Key.W / 2);
            return (gap < 0 ? Math.Max(0, 1 + gap) : Math.Exp(-gap * 0.3)) * Math.Max(0, 1 - age / 1.3);
        }

        /// <summary>A crooked bolt from top to bottom through the key. It flickers and also lights up the sky a little.</summary>
        static double Lightning(Key k, Reaction.Hit h, double age)
        {
            double x = h.Key.X + h.Key.W / 2; int step = k.Y > h.Key.Y ? 1 : -1;
            for (int y = (int)h.Key.Y; y != (int)k.Y; y += step) x += Rnd(h.Seed * 31 + 7, y + step) * 3 - 1.5;
            double off = Math.Max(0, Math.Abs(k.X + k.W / 2 - x) - k.W / 2);
            double flicker = 0.55 + 0.45 * Rnd(h.Seed + 900, (int)(age * 14)), fade = 1 - age / 0.9;
            return Math.Max(0, Math.Max(1 - off * 1.4, 0.16) * flicker * fade);
        }

        /// <summary>0 letters, 1 numbers and symbols, 2 the top row and arrows, 3 everything else.</summary>
        static int Group(Key k)
        {
            bool one = k.Label.Length == 1;
            if (one && k.Label[0] >= 'A' && k.Label[0] <= 'Z') return 0;
            if (k.Y == 0 || k.Scan == 0x148 || k.Scan == 0x14B || k.Scan == 0x14D || k.Scan == 0x150) return 2;
            return one ? 1 : 3;
        }

        /// <summary>Fills from left to right the faster you type.</summary>
        static int Meter(Key k, double t, int[] c, Reaction r)
        {
            double energy = 0;
            foreach (var h in r.Hits) { double age = t - h.At; energy += Math.Exp(-age * 1.1) * Math.Max(0, 1 - age / 5); }
            double v = 1 - Math.Exp(-energy / 5);
            return Mix(c[0], Ramp(c.Skip(1).ToArray(), X(k)), (v * 1.15 - X(k)) * 10);
        }

        /// <summary>The keys used most get the last color. 25 presses are needed before anything reaches it.</summary>
        static int Heat(Key k, double t, int[] c, Reaction r)
        {
            return Ramp(c, Math.Sqrt(r.Counts[Layout.Keys.IndexOf(k)] / (double)Math.Max(25, r.Counts.Max())));
        }

        public static LightPreset Find(string id) { return All.FirstOrDefault(p => p.Id == id); }

        /// <summary>1 is slow, 50 is normal, 100 is four times that.</summary>
        public static double Rate(int speed) { return 0.2 * Math.Pow(2, Math.Max(1, Math.Min(100, speed)) / 25.0); }

        /// <summary>Saved settings are never trusted blindly: anything out of range goes back to the preset.</summary>
        public static LightParams Clean(LightPreset preset, LightParams p)
        {
            var d = preset.Defaults();
            if (p == null) return d;
            if (p.Colors != null && p.Colors.Length >= preset.MinColors && p.Colors.Length <= preset.MaxColors) d.Colors = p.Colors.Select(c => c & 0xFFFFFF).ToArray();
            if (p.Speed >= 1 && p.Speed <= 100) d.Speed = p.Speed;
            d.Reverse = p.Reverse;
            return d;
        }

        static double X(Key k) { return (k.X + k.W / 2) / Layout.Width; }
        static double Y(Key k) { return (k.Y + 0.5) / Layout.Height; }
        static double Frac(double v) { return v - Math.Floor(v); }

        /// <summary>Repeatable pseudo-random number from 0 to 1.</summary>
        static double Rnd(int a, int b)
        {
            uint h = unchecked((uint)a * 374761393u + (uint)b * 668265263u);
            h = unchecked((h ^ h >> 13) * 1274126177u);
            return ((h ^ h >> 16) & 0xFFFFFF) / (double)0x1000000;
        }

        static double Noise(int lane, double at)
        {
            int i = (int)Math.Floor(at); double f = at - i; f = f * f * (3 - 2 * f);
            return Rnd(lane, i) * (1 - f) + Rnd(lane, i + 1) * f;
        }

        static int Twinkle(Key k, double t, int[] c, double d)
        {
            double at = t * 0.8 + Rnd(k.Light, 7); int slot = (int)Math.Floor(at);
            if (Rnd(k.Light, slot) > 0.3) return c[0];
            return Mix(c[0], c[1 + (int)(Rnd(k.Light + 500, slot) * (c.Length - 1))], Math.Sin(Math.PI * Frac(at)));
        }

        static int Fire(Key k, double t, int[] c, double d)
        {
            double flicker = Noise((int)(k.X * 1.5), t * 3 + k.Y * 0.8) * 0.6 + Noise(k.Light + 300, t * 5) * 0.4;
            double heat = Math.Max(0, Math.Min(1, (0.15 + Y(k) * 0.85) * (0.45 + flicker * 0.8)));
            return heat < 0.25 ? Mix(0, c[0], heat * 4) : Ramp(c, (heat - 0.25) / 0.75);
        }

        static int Rain(Key k, double t, int[] c, double d)
        {
            int col = (int)(k.X + k.W / 2);
            double y = d > 0 ? Y(k) : 1 - Y(k);
            double head = Frac(t * 0.45 * (0.6 + 0.8 * Rnd(col, 1)) + Rnd(col, 2)) * 1.9 - 0.2, gap = head - y;
            double level = gap >= 0 ? Math.Max(0, 1 - gap * 1.7) : Math.Max(0, 1 + gap * 7);
            return Mix(c[0], c[1], level);
        }

        public static int Mix(int a, int b, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            int r = 0;
            for (int s = 16; s >= 0; s -= 8)
            {
                int x = a >> s & 255, y = b >> s & 255;
                r |= (int)Math.Round(x + (y - x) * t) << s;
            }
            return r;
        }

        /// <summary>First color at 0, last color at 1.</summary>
        static int Ramp(int[] c, double t)
        {
            double at = Math.Max(0, Math.Min(1, t)) * (c.Length - 1); int i = Math.Min((int)at, c.Length - 2);
            return Mix(c[i], c[i + 1], at - i);
        }

        /// <summary>Goes through every color and back to the first one without a jump.</summary>
        static int Loop(int[] c, double t)
        {
            double at = Frac(t) * c.Length; int i = (int)at % c.Length;
            return Mix(c[i], c[(i + 1) % c.Length], at - Math.Floor(at));
        }

        public static int Hue(double h) { return Hsv(Frac(h), 1, 1); }

        public static int Hsv(double h, double s, double v)
        {
            Func<double, int> ch = n =>
            {
                double k = (n + h * 6) % 6;
                return (int)Math.Round(255 * (v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1))));
            };
            return ch(5) << 16 | ch(3) << 8 | ch(1);
        }

        public static void ToHsv(int rgb, out double h, out double s, out double v)
        {
            double r = (rgb >> 16 & 255) / 255.0, g = (rgb >> 8 & 255) / 255.0, b = (rgb & 255) / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
            v = max; s = max == 0 ? 0 : d / max;
            h = d == 0 ? 0 : max == r ? Frac((g - b) / d / 6) : max == g ? ((b - r) / d + 2) / 6 : ((r - g) / d + 4) / 6;
        }
    }
}
