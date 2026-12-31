using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace M15Control
{
    /// <summary>
    /// Owns the keyboard lights on one background thread. Still designs are sent once; animations are drawn about 16 times a second.
    /// Only the newest request matters, so dragging a slider never queues USB traffic.
    /// </summary>
    public sealed class LightShow : IDisposable
    {
        class Plan { public LightPreset Preset; public LightParams Params; public int[] Still; public int Brightness; }

        const int FrameMs = 50;
        readonly IKeyboardLights _hw;
        readonly AutoResetEvent _wake = new AutoResetEvent(false);
        volatile Plan _plan;
        volatile bool _claimed, _stop, _full;
        Thread _thread;
        double _clock;
        int[] _last;
        int _level = -1;
        readonly List<Key> _pressed = new List<Key>();  // waiting for the next frame
        readonly Random _random = new Random();
        Reaction _react = new Reaction();
        string _reactFor;
        int _seed;
        double _quiet, _nextDrop;

        /// <summary>Draws the readings over each frame, null = nothing to draw. Called on the background thread.</summary>
        public volatile Func<int[], int[]> Over;
        /// <summary>A reading changed, so a still design must be drawn again.</summary>
        public void Again() { _wake.Set(); }

        /// <summary>Every new frame, in Layout.Keys order. Raised on the background thread.</summary>
        public event Action<int[]> Frame;
        public event Action<string> Failed;

        public LightShow(IKeyboardLights hw) { _hw = hw; }
        public void Start() { _thread = new Thread(Loop) { IsBackground = true, Name = "lights" }; _thread.Start(); }

        public void Play(LightPreset preset, LightParams p, int brightness) { Set(new Plan { Preset = preset, Params = p.Copy(), Brightness = brightness }); }
        public void Still(int[] colors, int brightness) { Set(new Plan { Still = colors, Brightness = brightness }); }
        void Set(Plan p) { _plan = p; _wake.Set(); }

        /// <summary>A key went down. Only reactive presets use it.</summary>
        public void Press(Key k)
        {
            var p = _plan;
            if (p == null || p.Preset == null || !p.Preset.Reactive) return;
            lock (_pressed) if (_pressed.Count < 32) _pressed.Add(k);
            _wake.Set();
        }

        /// <summary>Adds new presses and forgets the ones that already faded. Returns whether something is still moving.</summary>
        bool React(LightPreset p, double seconds)
        {
            if (_reactFor != p.Id) { _reactFor = p.Id; _react = new Reaction(); _quiet = _nextDrop = 0; }
            Key[] keys;
            lock (_pressed) { keys = _pressed.ToArray(); _pressed.Clear(); }
            _quiet = keys.Length > 0 ? 0 : _quiet + seconds;
            foreach (Key k in keys) { _react.Counts[Layout.Keys.IndexOf(k)]++; Drop(p, k); }
            if (p.IdleDrops && _quiet > 2.5 && (_nextDrop -= seconds) <= 0)
            {
                Drop(p, Layout.Keys[_random.Next(Layout.Keys.Count)]);
                _nextDrop = 0.7 + _random.NextDouble() * 1.6;
            }
            _react.Hits.RemoveAll(h => _clock - h.At >= p.Life);
            if (_react.Hits.Count > 24) _react.Hits.RemoveRange(0, _react.Hits.Count - 24);
            return p.IdleDrops || _react.Hits.Count > 0;
        }

        void Drop(LightPreset p, Key k) { if (p.Life > 0) _react.Hits.Add(new Reaction.Hit { Key = k, At = _clock, Seed = _seed++ & 0xFFFF }); }

        /// <summary>After sleep the keyboard goes back to its own effect, so everything must be sent again.</summary>
        public void Reclaim() { _claimed = false; _wake.Set(); }

        /// <summary>Fn+F7 may also change the brightness inside the keyboard. This puts it back to full, since the colors already carry it.</summary>
        public void FullPower() { _full = true; _wake.Set(); }

        /// <summary>Fn+F7 was pressed: the keyboard now uses this level. Raised on the background thread.</summary>
        public event Action<int> LevelChanged;
        const int AskMs = 300;
        int _hwLevel = -1, _askedAt;

        /// <summary>Fn+F7 sends nothing to Windows, so the keyboard is asked now and then. After a frame that sets the level, the first answer only counts as the start.</summary>
        public void AskLevel()
        {
            int now = _hw.ReadLevel(), was = _hwLevel;
            if (now < 0) return;
            _hwLevel = now;
            if (was >= 0 && was != now) { var h = LevelChanged; if (h != null) h(now); }
        }

        void Loop()
        {
            var watch = Stopwatch.StartNew();
            int wait = Timeout.Infinite;
            while (true)
            {
                _wake.WaitOne(wait);
                if (_stop) return;
                double dt = Math.Min(0.2, watch.Elapsed.TotalSeconds); watch.Restart();
                try
                {
                    bool moving = Step(dt);
                    if (_plan != null && _hw.KeepsLevel && unchecked(Environment.TickCount - _askedAt) >= AskMs) { _askedAt = Environment.TickCount; AskLevel(); }
                    // If the keyboard is slow to answer, slow down with it instead of hogging the USB bus.
                    int spent = (int)watch.ElapsedMilliseconds;
                    wait = moving ? Math.Max(FrameMs - spent, Math.Max(10, spent)) : _plan != null && _hw.KeepsLevel ? AskMs : Timeout.Infinite;
                }
                catch (HardwareException e)
                {
                    _plan = null; _claimed = false; wait = Timeout.Infinite;
                    var f = Failed; if (f != null) f(e.Message);
                }
                catch (ObjectDisposedException) { return; }
            }
        }

        /// <summary>Draws and sends one frame. Returns whether another one is needed.</summary>
        public bool Step(double seconds)
        {
            Plan p = _plan;
            if (p == null) return false;
            if (!_claimed) { _claimed = true; _hw.StopBuiltInEffect(); _full = true; }
            bool whole = _full || !_hw.KeepsLevel; // the first frame, the ones that must win over Fn+F7, and every one on keyboards that do not keep their own level
            if (_full) { _full = false; _hw.SetBrightness(100); _last = null; _hwLevel = -1; _askedAt = Environment.TickCount; }
            if (p.Brightness != _level) { _level = p.Brightness; _last = null; }
            bool moving = p.Preset != null && p.Preset.Animated;
            if (moving) _clock += seconds * Effects.Rate(p.Params.Speed);
            if (p.Preset != null && p.Preset.Reactive) moving = React(p.Preset, seconds);
            else { _reactFor = null; _react = new Reaction(); lock (_pressed) _pressed.Clear(); }
            int[] f = p.Preset != null ? p.Preset.Frame(_clock, p.Params, _react) : p.Still;
            var over = Over; if (over != null) f = over(f);
            if (_last == null || !_last.SequenceEqual(f))
            {
                _hw.SetKeys(f, _level, whole); _last = f;
                var h = Frame; if (h != null) h(f);
            }
            return moving;
        }

        public void Dispose()
        {
            _stop = true; _wake.Set();
            if (_thread != null) _thread.Join(1000);
            _hw.Dispose();
        }
    }
}
