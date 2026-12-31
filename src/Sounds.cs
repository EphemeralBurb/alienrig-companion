using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace M15Control
{
    /// <summary>
    /// Short, faint sounds for what the user does in the window. They are calculated here from a few notes, so there are no sound files.
    /// Nothing plays while the window is hidden: a shortcut in the middle of a game stays silent.
    /// </summary>
    static class Sounds
    {
        public const string Off = "off", Faint = "faint", Soft = "soft";
        public static readonly string[][] All = { new[] { Off, "Off" }, new[] { Faint, "Faint" }, new[] { Soft, "Soft" } };
        public const string Tap = "tap", Pick = "pick", On = "on", Not = "not", Page = "page", Done = "done", Notice = "notice";

        public const int Rate = 44100;
        /// <summary>Start in ms, note in Hz, how fast it fades in ms and how loud it is next to the others.</summary>
        static readonly Dictionary<string, double[][]> Notes = new Dictionary<string, double[][]>
        {
            { Tap, new[] { new double[] { 0, 740, 22, 0.8 } } },
            { Pick, new[] { new double[] { 0, 988, 26, 0.8 } } },
            { On, new[] { new double[] { 0, 659, 34, 0.8 }, new double[] { 55, 988, 60, 0.9 } } },
            { Not, new[] { new double[] { 0, 784, 34, 0.8 }, new double[] { 55, 523, 60, 0.9 } } },
            { Page, new[] { new double[] { 0, 523, 60, 0.6 }, new double[] { 18, 784, 70, 0.5 } } },
            { Done, new[] { new double[] { 0, 523, 110, 0.6 }, new double[] { 75, 659, 120, 0.6 }, new double[] { 150, 988, 200, 0.7 } } },
            { Notice, new[] { new double[] { 0, 587, 90, 0.8 }, new double[] { 110, 494, 150, 0.8 } } },
        };
        public static IEnumerable<string> Kinds { get { return Notes.Keys; } }

        /// <summary>The settings decide the level, and the window whether anything plays at all.</summary>
        public static string Level = Off; public static Func<bool> Awake = () => false;
        /// <summary>The last one that was asked for, and how many. For the tests.</summary>
        public static string Last = ""; public static int Count; public static bool Mute;

        static readonly Dictionary<string, IntPtr> Made = new Dictionary<string, IntPtr>(); static readonly object Gate = new object(); static int _at;

        public static double Loud(string level) { return level == Soft ? 0.13 : level == Faint ? 0.05 : 0; }

        /// <summary>A whole WAV file: 16 bits, one channel. Each note starts in 4 ms and fades out, so there are no clicks.</summary>
        public static byte[] Wave(string kind, double loud)
        {
            var notes = Notes[kind]; int n = (int)(notes.Max(x => x[0] + x[2] * 7) * Rate / 1000); var sum = new double[n];
            foreach (var x in notes)
                for (int i = (int)(x[0] * Rate / 1000), t = 0; i < n; i++, t++)
                {
                    double ms = t * 1000.0 / Rate, up = ms < 4 ? 0.5 - 0.5 * Math.Cos(Math.PI * ms / 4) : 1, a = 2 * Math.PI * x[1] * t / Rate;
                    sum[i] += x[3] * up * Math.Exp(-ms / x[2]) * (Math.Sin(a) + 0.18 * Math.Sin(2 * a) * Math.Exp(-ms / x[2])) / 1.18;
                }
            using (var m = new MemoryStream()) using (var w = new BinaryWriter(m))
            {
                w.Write(new[] { 'R', 'I', 'F', 'F' }); w.Write(36 + n * 2); w.Write("WAVEfmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data".ToCharArray()); w.Write(n * 2);
                for (int i = 0; i < n; i++) { double end = Math.Min(1, (n - i) / (Rate * 0.005)); w.Write((short)Math.Round(Math.Max(-1, Math.Min(1, sum[i] * loud * end)) * 32767)); }
                w.Flush(); return m.ToArray();
            }
        }

        public static void Play(string kind)
        {
            if (Level == Off || !Awake()) return; int now = Environment.TickCount; if (kind != Notice && kind != Done && Count > 0 && unchecked(now - _at) < 45) return; _at = now; Last = kind; Count++; if (Mute) return;
            string level = Level; Task.Run(() => { lock (Gate) try { PlaySound(Get(kind, level), IntPtr.Zero, 0x4 | 0x1 | 0x2); } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { } }); // from memory, without waiting, and silence if it cannot
        }

        /// <summary>Windows reads it while it plays, so it stays in one place until the app closes.</summary>
        static IntPtr Get(string kind, string level)
        {
            IntPtr p; string key = kind + level; if (Made.TryGetValue(key, out p)) return p;
            var wave = Wave(kind, Loud(level)); p = Marshal.AllocHGlobal(wave.Length); Marshal.Copy(wave, 0, p, wave.Length); return Made[key] = p;
        }

        /// <summary>One place for all the buttons, switches and options of the app.</summary>
        public static void Listen()
        {
            EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => { string kind = Of(s); if (kind != null && ReferenceEquals(s, e.OriginalSource)) Play(kind); }), true);
            EventManager.RegisterClassHandler(typeof(Slider), Thumb.DragCompletedEvent, new DragCompletedEventHandler((s, e) => Play(Pick)), true);
        }

        public static string Of(object button)
        {
            if (button is RepeatButton) return null; var r = button as RadioButton; if (r != null) return (r.Name ?? "").StartsWith("Nav") || (r.Name ?? "").StartsWith("Tab") ? Page : Pick;
            var t = button as ToggleButton; return t != null ? t.IsChecked == true ? On : Not : Tap;
        }

        [DllImport("winmm.dll", EntryPoint = "PlaySoundW")] static extern bool PlaySound(IntPtr wave, IntPtr module, uint flags);
    }
}
