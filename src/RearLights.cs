using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace M15Control
{
    /// <summary>How the halo or the alienhead should look.</summary>
    public class RearLight
    {
        public const string Match = "match", Color_ = "color", Breathing = "breathing", Cycle = "cycle", Off = "off", Heat = "heat";
        public string Mode { get; set; }
        public int Color { get; set; }
        public int Speed { get; set; }
        public RearLight() { Mode = Match; Color = 0x00E5FF; Speed = 50; }
        public void Take(RearLight o) { if (o == null) return; Mode = o.Mode; Color = o.Color; Speed = o.Speed; }
        public RearLight Copy() { return (RearLight)MemberwiseClone(); }

        public static readonly string[][] Modes = { new[] { Match, "Match Keys" }, new[] { Color_, "Color" }, new[] { Breathing, "Breathing" }, new[] { Cycle, "Color Cycle" }, new[] { Heat, "Temperature" }, new[] { Off, "Off" } };

        /// <summary>In one word, as a profile keeps it: "off", "color:FF2010", "breathing:FF2010:50" or "cycle:50".</summary>
        public string Word { get { return Mode == Color_ ? Mode + ":" + Color.ToString("X6") : Mode == Breathing ? Mode + ":" + Color.ToString("X6") + ":" + Speed : Mode == Cycle ? Mode + ":" + Speed : Mode; } }

        /// <summary>Null when it is not one of those words, also for "" = left alone.</summary>
        public static RearLight Read(string word)
        {
            var w = (word ?? "").Split(':'); if (!Modes.Any(m => m[0] == w[0])) return null; var l = new RearLight { Mode = w[0] }; int n; bool color = w[0] == Color_ || w[0] == Breathing;
            if (color && w.Length > 1 && int.TryParse(w[1], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out n)) l.Color = n & 0xFFFFFF;
            int at = color ? 2 : 1; if (w[0] != Color_ && w.Length > at && int.TryParse(w[at], out n)) l.Speed = Math.Max(1, Math.Min(100, n));
            return l;
        }
    }

    /// <summary>What each light of the case controller is. The user tells the app once, because Dell numbers them differently in every model.</summary>
    public static class RearRole
    {
        public const int Nothing = 0, Halo = 1, HaloLeft = 2, HaloRight = 3, Head = 4, Power = 5;
        /// <summary>Quarters of a keyboard without a light for each key, left to right. They follow the lighting presets.</summary>
        public const int Zone1 = 6, Zone2 = 7, Zone3 = 8, Zone4 = 9;
        public static bool IsZone(int role) { return role >= Zone1 && role <= Zone4; }

        /// <summary>
        /// The lights to try. Number 2 is the power button in most similar models (m15 R3, R4, R6, m17 R5), and its color shows battery and charging,
        /// so it is tried only if the user found the power button somewhere else.
        /// </summary>
        public static List<byte> ToTry(int count, int[] roles)
        {
            var list = Enumerable.Range(0, count).Where(i => i != 2).Select(i => (byte)i).ToList();
            if (count > 2 && roles.Contains(Power)) list.Add(2);
            return list;
        }
    }

    public interface IRearLights : IDisposable
    {
        int Count { get; }
        /// <summary>0 = the way AlienFX does it, 1 = the way OpenRGB does it. Not every controller answers to both.</summary>
        int Method { get; set; }
        /// <summary>Shows one picture: every light the app is in charge of, with its LED color 0xRRGGBB. "fresh" also sets them to full brightness.</summary>
        void Show(IDictionary<byte, int> lights, bool fresh);
        /// <summary>What the controller answered lately, for the log.</summary>
        string Trace { get; }
    }

    /// <summary>
    /// Packets for the case light controller 187C:0550, as documented by OpenRGB and by T-Troll's AlienFX SDK (MIT).
    /// Only commands that are forgotten at the next restart are used: nothing is written to the controller's memory.
    /// </summary>
    public static class Elc
    {
        public const int Size = 34;
        const int Most = 25; // lights that fit in one packet
        static IEnumerable<byte[]> Split(byte[] zones) { for (int i = 0; i < zones.Length; i += Most) yield return zones.Skip(i).Take(Most).ToArray(); }
        static byte[] Packet(params byte[] command) { var b = new byte[Size]; b[1] = 0x03; Array.Copy(command, 0, b, 2, command.Length); return b; }
        public static byte[] AskStatus() { return Packet(0x20, 0x01); }

        /// <summary>The colors only show between "new" and "play", and the picture lives in a slot that is not saved.</summary>
        public static List<byte[]> Picture(IDictionary<byte, int> lights, int method)
        {
            var list = new List<byte[]>();
            if (method == 0) { list.Add(Packet(0x21, 0, 4, 0, 0xFF)); list.Add(Packet(0x21, 0, 1, 0, 0xFF)); }
            else { list.Add(Packet(0x21, 0, 4, 0xFF, 0xFF)); list.Add(Packet(0x21, 0, 1, 0xFF, 0xFF)); }
            foreach (var g in lights.GroupBy(x => x.Value))
            foreach (var zones in Split(g.Select(x => x.Key).ToArray()))
            {
                byte r = (byte)(g.Key >> 16), gr = (byte)(g.Key >> 8), b = (byte)g.Key;
                if (method == 0) { list.Add(Color(zones, r, gr, b)); continue; }
                list.Add(Packet(new byte[] { 0x23, 1, 0, (byte)zones.Length }.Concat(zones).ToArray()));
                list.Add(Packet(0x24, 0, 0x07, 0xD0, 0, 0xFA, r, gr, b));
            }
            list.Add(method == 0 ? Packet(0x21, 0, 3, 0, 0xFF) : Packet(0x21, 0, 3, 0xFF, 0xFF));
            return list;
        }
        public static byte[] AskConfig() { return Packet(0x20, 0x02); }
        public static IEnumerable<byte[]> Bright(byte[] all) { return Split(all).Select(zones => Packet(new byte[] { 0x26, 0, 0, (byte)zones.Length }.Concat(zones).ToArray())); }
        public static byte[] Color(byte[] zones, byte r, byte g, byte b) { return Packet(new byte[] { 0x27, r, g, b, 0, (byte)zones.Length }.Concat(zones).ToArray()); }
    }

    public sealed class FakeRear : IRearLights
    {
        public readonly Dictionary<byte, int> Now = new Dictionary<byte, int>();
        public int Calls;
        public int Count { get { return 5; } }
        public int Method { get; set; }
        public string Trace { get { return "simulated"; } }
        public void Show(IDictionary<byte, int> lights, bool fresh) { lock (Now) foreach (var x in lights) Now[x.Key] = x.Value; Calls++; }
        public int At(byte z) { lock (Now) { int c; return Now.TryGetValue(z, out c) ? c : -1; } }
        public void Dispose() { }
    }

    public sealed class HidRear : IRearLights
    {
        readonly SafeFileHandle _h;
        public int Count { get; private set; }

        HidRear(SafeFileHandle h)
        {
            _h = h;
            Send(Elc.AskConfig()); Thread.Sleep(60);
            var a = new byte[Elc.Size];
            if (!HidD_GetInputReport(_h, a, a.Length) || a[1] != 3 || a[2] != 0x20 || a[3] != 2 || a[6] == 0 || a[6] > 64) throw new HardwareException("The rear lights did not answer.");
            Count = a[6];
        }

        /// <summary>Null when the laptop does not have this controller.</summary>
        public static HidRear Open(int id)
        {
            var h = HidLights.OpenDevice("vid_187c&pid_" + id.ToString("x4"), 0xFF00, 1, 0, Elc.Size, "Windows did not allow access to the rear lights.");
            if (h == null) return null;
            try { return new HidRear(h); } catch { h.Dispose(); throw; }
        }

        public int Method { get; set; }
        string _trace = "";
        public string Trace { get { return _trace; } }

        public void Show(IDictionary<byte, int> lights, bool fresh)
        {
            string trace = "method " + Method + ":" + Ready();
            foreach (var p in Elc.Picture(lights, Method)) { Send(p); trace += " " + p[2].ToString("X2") + "/" + p[4] + (fresh ? Answer() : ""); }
            if (fresh) { trace += Ready(); foreach (var p in Elc.Bright(lights.Keys.ToArray())) Send(p); trace += " 26" + Answer(); }
            _trace = trace;
        }

        /// <summary>Waits while the controller is busy with the last picture (0x22), but never long.</summary>
        string Ready() { string a = ""; for (int i = 0; i < 15; i++) { a = Answer(); if (!a.StartsWith("=22")) break; Thread.Sleep(20); } return a; }
        string Answer() { var a = new byte[Elc.Size]; return HidD_GetInputReport(_h, a, a.Length) ? "=" + BitConverter.ToString(a, 2, 4) : "=none"; }
        void Send(byte[] p) { if (!HidD_SetOutputReport(_h, p, p.Length)) throw new HardwareException("The rear lights did not accept the command (error " + Marshal.GetLastWin32Error() + ")."); }
        public void Dispose() { _h.Dispose(); }

        [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] b, int n);
        [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetInputReport(SafeFileHandle h, byte[] b, int n);
    }

    /// <summary>Owns the halo and the alienhead on its own thread, so a slow controller never slows down the keys.</summary>
    public sealed class RearShow : IDisposable
    {
        class Plan { public int[] Roles; public RearLight Halo, Head; public bool On; public int MatchLevel, OwnLevel; public int Test = -1; }

        const int FrameMs = 60;
        public const int TestColor = 0xFF20C0;
        readonly IRearLights _hw;
        readonly AutoResetEvent _wake = new AutoResetEvent(false);
        volatile Plan _plan;
        volatile int[] _keys;
        volatile bool _claimed, _stop;
        Thread _thread;
        double _clock;
        readonly Dictionary<int, double[]> _soft = new Dictionary<int, double[]>();
        readonly Dictionary<byte, int> _sent = new Dictionary<byte, int>();
        public event Action<string> Failed;
        /// <summary>The picture on screen changed, see Screen.</summary>
        public event Action Shown;
        readonly int[] _screen = new int[10];
        /// <summary>How a role looks to the eye now, for the drawing in the window. 0 = dark.</summary>
        public int Screen(int role) { return _screen[role]; }

        public RearShow(IRearLights hw) { _hw = hw; }
        public int Count { get { return _hw.Count; } }
        /// <summary>Some Dell G laptops say that they have four lights and number them from 16, so the documented numbers go further than the count.</summary>
        public int Reach;
        public string Trace { get { return _hw.Trace; } }
        public int Method { get { return _hw.Method; } set { _hw.Method = value; _claimed = false; } }
        public void Start() { _thread = new Thread(Loop) { IsBackground = true, Name = "rear lights" }; _thread.Start(); }

        public void Play(int[] roles, RearLight halo, RearLight head, bool on, int matchLevel, int ownLevel)
        {
            Set(new Plan { Roles = (int[])roles.Clone(), Halo = halo.Copy(), Head = head.Copy(), On = on, MatchLevel = matchLevel, OwnLevel = ownLevel });
        }

        /// <summary>Lights one zone in pink, and switches off the ones already known not to be the power button.</summary>
        public void Test(int zone, int[] roles) { Set(new Plan { Roles = (int[])roles.Clone(), Test = zone }); }

        public void Rest() { _plan = null; }
        void Set(Plan p) { _plan = p; _wake.Set(); }

        /// <summary>The keys have a new frame. Match Keyboard follows it.</summary>
        public void Keys(int[] frame) { _keys = frame; var p = _plan; if (p != null && p.Test < 0 && (p.Roles.Any(RearRole.IsZone) || p.On && (p.Halo.Mode == RearLight.Match || p.Head.Mode == RearLight.Match))) _wake.Set(); }

        volatile int _heat = LiveInfo.HeatColor(40);
        /// <summary>The color of the temperature now, for the lights that show it.</summary>
        public void Warm(int color) { if (_heat == color) return; _heat = color; var p = _plan; if (p != null && p.Test < 0 && p.On && (p.Halo.Mode == RearLight.Heat || p.Head.Mode == RearLight.Heat)) _wake.Set(); }

        /// <summary>Sleep and the charger make the controller show its own colors again, so everything must be sent again.</summary>
        public void Reclaim() { _claimed = false; _wake.Set(); }

        void Loop()
        {
            var watch = Stopwatch.StartNew(); int wait = Timeout.Infinite;
            while (true)
            {
                _wake.WaitOne(wait);
                int early = FrameMs - (int)Math.Min(FrameMs, watch.ElapsedMilliseconds);
                if (early > 0 && !_stop) Thread.Sleep(early);
                if (_stop) return;
                double dt = Math.Min(0.2, watch.Elapsed.TotalSeconds); watch.Restart();
                try { wait = Step(dt) ? FrameMs : Timeout.Infinite; }
                catch (HardwareException e) { _plan = null; _claimed = false; wait = Timeout.Infinite; var f = Failed; if (f != null) f(e.Message); }
                catch (ObjectDisposedException) { return; }
            }
        }

        /// <summary>Sends what changed. Returns whether another frame is needed.</summary>
        public bool Step(double seconds)
        {
            Plan p = _plan;
            if (p == null) return false;
            _clock += seconds; var seen = (int[])_screen.Clone();
            var want = new Dictionary<byte, int>(); bool moving = false;
            for (int i = 0; i < p.Roles.Length && i < Math.Max(_hw.Count, Reach); i++)
            {
                int role = p.Roles[i], c;
                if (p.Test >= 0) { if (i == p.Test) c = TestColor; else if (role != RearRole.Power && _sent.ContainsKey((byte)i)) c = 0; else continue; }
                else if ((role < RearRole.Halo || role > RearRole.Head) && !RearRole.IsZone(role)) continue;
                else if (!Look(p, role, seconds, ref moving, out c)) continue;
                want[(byte)i] = c;
            }
            if (p.Test >= 0) Array.Clear(_screen, 0, _screen.Length);
            if (!seen.SequenceEqual(_screen)) { var h = Shown; if (h != null) h(); }
            if (!_claimed) { _claimed = true; _sent.Clear(); }
            bool fresh = want.Keys.Any(z => !_sent.ContainsKey(z));
            if (want.Any(x => { int old; return !_sent.TryGetValue(x.Key, out old) || old != x.Value; }))
            {
                _hw.Show(want, fresh); // always all of them: a new picture replaces the last one
                _sent.Clear(); foreach (var x in want) _sent[x.Key] = x.Value;
            }
            return moving;
        }

        /// <summary>The LED color of one light now. False = leave it as it is.</summary>
        bool Look(Plan p, int role, double seconds, ref bool moving, out int led)
        {
            var l = role == RearRole.Head ? p.Head : p.Halo; int c = l.Color, level = p.OwnLevel; led = 0;
            bool zone = RearRole.IsZone(role); if (!zone && (!p.On || l.Mode == RearLight.Off)) { _screen[role] = 0; return true; }
            double t = _clock * Effects.Rate(l.Speed);
            if (zone) { if (!Follow(role, seconds, ref moving, out c)) return false; level = p.MatchLevel; }
            else if (l.Mode == RearLight.Heat) c = _heat;
            else if (l.Mode == RearLight.Cycle) { moving = true; c = Effects.Hue(t / 12); }
            else if (l.Mode == RearLight.Breathing) { moving = true; c = Effects.Mix(0, c, 0.5 - 0.5 * Math.Cos(t * Math.PI / 2)); }
            else if (l.Mode == RearLight.Match)
            {
                if (!Follow(role, seconds, ref moving, out c)) return false;
                level = p.MatchLevel;
            }
            _screen[role] = Effects.Mix(0, c, V5.Look(level));
            led = V5.Led(c >> 16, level) << 16 | V5.Led(c >> 8, level) << 8 | V5.Led(c, level);
            return true;
        }

        /// <summary>Moves softly to the color of the keys next to this light. False = there are no keys yet.</summary>
        bool Follow(int role, double seconds, ref bool moving, out int c)
        {
            c = 0; var keys = _keys; if (keys == null) return false;
            double[] to = Sample(keys, role), at;
            if (!_soft.TryGetValue(role, out at)) _soft[role] = at = (double[])to.Clone();
            double step = Math.Min(1, seconds * 7); bool near = true;
            for (int i = 0; i < 3; i++) { at[i] += (to[i] - at[i]) * step; near &= Math.Abs(to[i] - at[i]) < 2; }
            if (near) Array.Copy(to, at, 3); else moving = true;
            c = (int)at[0] << 16 | (int)at[1] << 8 | (int)at[2]; return true;
        }

        /// <summary>The color of the keys closest to a light. Bright keys count more, so a few lit keys on a dark keyboard still show.</summary>
        public static double[] Sample(int[] keys, int role)
        {
            // In sixteenths of the keyboard
            double unit = Layout.Width / 16, from = 0, to = 16;
            if (role == RearRole.HaloLeft) to = 3; else if (role == RearRole.HaloRight) from = 13; else if (role == RearRole.Head) { from = 6.5; to = 9.5; }
            else if (RearRole.IsZone(role)) { from = (role - RearRole.Zone1) * 4; to = from + 4; }
            from *= unit; to *= unit;
            double r = 0, g = 0, b = 0, all = 0;
            for (int i = 0; i < Layout.Keys.Count && i < keys.Length; i++)
            {
                double mid = Layout.Keys[i].X + Layout.Keys[i].W / 2;
                if (mid < from || mid > to) continue;
                int c = keys[i], cr = c >> 16 & 255, cg = c >> 8 & 255, cb = c & 255; double w = Math.Max(cr, Math.Max(cg, cb)) + 1;
                r += cr * w; g += cg * w; b += cb * w; all += w;
            }
            return all == 0 ? new double[3] : new[] { r / all, g / all, b / all };
        }

        public void Dispose() { _stop = true; _wake.Set(); if (_thread != null) _thread.Join(1000); _hw.Dispose(); }
    }
}