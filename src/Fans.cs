using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Threading;

namespace M15Control
{
    public class HardwareException : Exception
    {
        public HardwareException(string message) : base(message) { }
        public HardwareException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>Everything the app may do to the thermal hardware. Index 0 = CPU, 1 = GPU.</summary>
    public interface IThermal : IDisposable
    {
        byte[] Profiles { get; }
        byte BalancedProfile { get; }
        int ReadTemp(int index);
        int ReadRpm(int index);
        byte ReadProfile();
        void SetProfile(byte id);
        void SetBoost(int index, int percent);
        /// <summary>The top speed that the BIOS lists for this fan, 0 = it does not say. The real one can be different.</summary>
        int ListedRpm(int index);
        /// <summary>False = this laptop is not known to accept fan commands, so only the readings are used.</summary>
        bool CanWrite { get; }
        /// <summary>Raw state of Dell's Game Shift (turbo). Only reads it. -1 = the laptop does not say.</summary>
        int ReadTurbo();
    }

    /// <summary>
    /// Alienware's own BIOS interface over WMI, no kernel driver.
    /// Operation numbers: https://docs.kernel.org/wmi/devices/alienware-wmi.html
    /// Only Thermal_Information (reads), Thermal_Control ops 1 and 2, and the read of GameShiftStatus are ever called.
    /// </summary>
    public sealed class WmiThermal : IThermal
    {
        const uint Failure = 0xFFFFFFFF, Failure2 = 0xFFFFFFFE;
        readonly ManagementObject _wmi;
        readonly object _lock = new object();
        // Every fan and sensor number that the Linux driver alienware-wmi-wmax lists for the CPU and for the GPU. Other fans stay with the BIOS.
        static readonly byte[][] FanIds = { new byte[] { 0x32, 0x3B }, new byte[] { 0x33, 0x3C } };
        static readonly byte[] Sensors = { 0x01, 0x06 };
        const byte GameMode = 0xAB; // needs Game Shift, which the app never switches
        readonly byte[][] _fans = new byte[2][];

        public byte[] Profiles { get; private set; }
        public byte BalancedProfile { get; private set; }
        public bool CanWrite { get; private set; }

        /// <summary>"known" = the model is in the list of laptops that accept the commands.</summary>
        public WmiThermal(bool known)
        {
            try
            {
                var search = new ManagementObjectSearcher("root\\wmi", "SELECT * FROM AWCCWmiMethodFunction");
                _wmi = search.Get().Cast<ManagementObject>().FirstOrDefault();
            }
            catch (Exception e) { throw new HardwareException("Windows did not allow access to the Alienware thermal interface.", e); }
            if (_wmi == null) throw new HardwareException("This computer does not have the Alienware thermal interface.");

            uint d = Info(2, 0);
            int fans = (int)(d & 0xFF), temps = (int)(d >> 8 & 0xFF), other = (int)(d >> 16 & 0xFF), profiles = (int)(d >> 24);
            if (fans < 1 || fans > 16 || temps < 1 || temps > 16 || other > 16 || profiles > 16) throw new HardwareException("The BIOS answered something the app does not understand, so nothing will be changed.");
            // The list has the fans, then the sensors, others, and the modes.
            var found = Enumerable.Range(0, fans).Select(Id).ToList(); var heat = Enumerable.Range(fans, temps).Select(Id).ToList();
            for (int i = 0; i < 2; i++) _fans[i] = FanIds[i].Where(found.Contains).ToArray();
            if (_fans.Any(f => f.Length == 0) || !Sensors.All(heat.Contains)) throw new HardwareException("The BIOS does not list a CPU fan and a GPU fan with their sensors, so nothing will be changed.");
            var list = new List<byte>();
            try { for (int i = 0; i < profiles; i++) { byte id = Id(fans + temps + other + i); if (id != GameMode && id != 0 && !list.Contains(id)) list.Add(id); } }
            catch (HardwareException) { } // some models list fewer than they count
            Profiles = list.ToArray();
            byte balanced = 0; try { balanced = (byte)Info(0x0A, 0); } catch (HardwareException) { }
            BalancedProfile = list.Contains(balanced) ? balanced : list.FirstOrDefault(x => x == 0xA0 || x == 0x97);
            CanWrite = known && BalancedProfile != 0;
        }
        byte Id(int index) { return (byte)(Info(3, (byte)index) & 0xFF); }

        uint Call(string method, uint arg)
        {
            lock (_lock)
            {
                uint r;
                try
                {
                    using (var p = _wmi.GetMethodParameters(method))
                    {
                        p["arg2"] = arg;
                        using (var o = _wmi.InvokeMethod(method, p, null)) r = Convert.ToUInt32(o["argr"]);
                    }
                }
                catch (Exception e) { throw new HardwareException("The BIOS did not answer (" + method + ").", e); }
                if (r == Failure || r == Failure2) throw new HardwareException("The BIOS rejected the command (" + method + " 0x" + arg.ToString("X") + ").");
                return r;
            }
        }

        uint Info(byte op, byte arg) { return Call("Thermal_Information", (uint)(op | arg << 8)); }

        public int ReadTemp(int i)
        {
            int t = (int)Info(4, Sensors[i]);
            if (t < 1 || t > 125) throw new HardwareException("Temperature out of range: " + t);
            return t;
        }
        public int ReadRpm(int i) { return _fans[i].Max(f => (int)Info(5, f)); }
        public int ListedRpm(int i) { try { return _fans[i].Max(f => (int)Info(9, f)); } catch (HardwareException) { return 0; } }
        public byte ReadProfile() { return (byte)Info(0x0B, 0); }

        public void SetProfile(byte id)
        {
            if (!CanWrite) throw new HardwareException("The app only reads the fans of this laptop.");
            if (id != 0 && !Profiles.Contains(id)) throw new HardwareException("Unknown mode: 0x" + id.ToString("X"));
            Call("Thermal_Control", (uint)(1 | id << 8));
        }

        public void SetBoost(int i, int percent)
        {
            if (!CanWrite) throw new HardwareException("The app only reads the fans of this laptop.");
            int b = Math.Max(0, Math.Min(100, percent));
            foreach (byte f in _fans[i]) Call("Thermal_Control", (uint)(2 | f << 8 | b << 16));
        }

        bool _noTurboState;
        public int ReadTurbo()
        {
            if (_noTurboState) return -1;
            try { return (int)Call("GameShiftStatus", 2); } // 2 = read; 1 would switch it and is never used
            catch (HardwareException) { _noTurboState = true; return -1; }
        }

        public void Dispose() { _wmi.Dispose(); }
    }

    /// <summary>Simulated laptop, for tests and screenshots. Never touches hardware.</summary>
    public sealed class FakeThermal : IThermal
    {
        public int[] Temps = { 62, 55 };
        public int[] Boost = { 0, 0 };
        public byte Profile = 0xA0;
        public bool FailReads, FailWrites;
        public bool BoostNeedsManual;   // a laptop that ignores the boost outside manual mode
        public int Writes, Listed = 5200;
        public bool CanWrite { get; set; }
        public FakeThermal() { CanWrite = true; }
        public int ListedRpm(int i) { return Listed; }
        public int ReadTurbo() { return Profile == 0 ? 1 : 0; }
        public byte[] Profiles { get { return new byte[] { 0xA0, 0xA1, 0xA5, 0xA3, 0xA4 }; } }
        public byte BalancedProfile { get { return 0xA0; } }
        public int ReadTemp(int i) { if (FailReads) throw new HardwareException("simulated failure"); return Temps[i]; }
        public int ReadRpm(int i) { return BoostNeedsManual && Profile != 0 ? 3600 : (Profile == 0xA3 ? 1200 : 1500) + Boost[i] * 37; }
        public byte ReadProfile() { if (FailReads) throw new HardwareException("simulated failure"); return Profile; }
        public void SetProfile(byte id) { if (FailWrites) throw new HardwareException("simulated failure"); Writes++; Profile = id; }
        public void SetBoost(int i, int p) { if (FailWrites) throw new HardwareException("simulated failure"); Writes++; Boost[i] = p; }
        public void Dispose() { }
    }

    public class CurvePoint
    {
        public int T { get; set; }
        public int B { get; set; }
        public CurvePoint() { }
        public CurvePoint(int t, int b) { T = t; B = b; }
    }

    public static class Curve
    {
        public const int MinT = 30, MaxT = 100;

        /// <summary>Sorted, in range and never falling as the temperature rises.</summary>
        public static List<CurvePoint> Clean(IEnumerable<CurvePoint> points)
        {
            var list = (points ?? new CurvePoint[0]).Where(p => p != null)
                .Select(p => new CurvePoint(Math.Max(MinT, Math.Min(MaxT, p.T)), Math.Max(0, Math.Min(100, p.B))))
                .OrderBy(p => p.T).ThenBy(p => p.B).ToList();
            for (int i = 1; i < list.Count; i++) if (list[i].B < list[i - 1].B) list[i].B = list[i - 1].B;
            if (list.Count == 0) list.Add(new CurvePoint(MinT, 100)); // nothing valid: full speed is the safe answer
            return list;
        }

        public static int Eval(IList<CurvePoint> c, double t)
        {
            if (t <= c[0].T) return c[0].B;
            for (int i = 1; i < c.Count; i++)
            {
                if (t > c[i].T) continue;
                double span = c[i].T - c[i - 1].T;
                if (span <= 0) return c[i].B;
                return (int)Math.Round(c[i - 1].B + (c[i].B - c[i - 1].B) * (t - c[i - 1].T) / span);
            }
            return c[c.Count - 1].B;
        }
    }

    public class Snapshot
    { public readonly int At = Environment.TickCount; 
        public int[] Temp = new int[2];
        public int[] Rpm = new int[2];
        public int[] Boost = new int[2];
        public byte Profile;
        public bool Valid, Curves, Emergency, Orphan;
        public int Turbo = -1;  // see IThermal.ReadTurbo
        public bool NoEffect;   // the fans ignored the curve, so it was turned off
        public bool Rival;      // another fan program just took over
        public string Tag;      // which preset the curves came from
        public string Message;
        public bool Testing;    // looking for the top speed
        public int TestedFor;   // readings so far
        public int[] Best;      // the top speeds, only in the reading that ends the test
    }

    /// <summary>
    /// Reads the sensors and, only while curves are on, drives the fans.
    /// Any doubt (failed reads, someone else changing the mode, another fan tool) gives control back to the BIOS.
    /// </summary>
    public sealed class FanEngine : IDisposable
    {
        public static readonly int[] EmergencyAt = { 95, 85 };
        const int EmergencyExit = 4;   // degrees below the limit before normal control returns; with 8 a warm GPU never got out
        const int Hysteresis = 3;      // degrees the temperature must drop before the fan slows down
        const int DownStep = 4;        // % per tick when slowing down, so the noise does not jump
        const int MaxFailures = 3;
        const int IgnoredTicks = 14;   // time for the fans to speed up
        // The curve only adds speed to what a Dell mode does, so its low part runs on Quiet and the rest on Balanced.
        const int QuietUnder = 15, QuietStart = 20, QuietOver = 25; // % of the fan that needs the most
        const int QuietCalm = 10;      // readings under QuietUnder before going back to Quiet, so the mode does not flip

        readonly IThermal _hw;
        readonly Func<string> _conflict;
        readonly string _marker;
        readonly object _lock = new object();
        readonly List<CurvePoint>[] _curves = new List<CurvePoint>[2];
        readonly double[] _heldTemp = new double[2];
        readonly int[] _applied = { -1, -1 };
        bool _on, _emergency;
        string _tag;
        int _failures, _ticks;
        byte _restore, _driving, _came;
        int _settle, _calm, _period = 1500;
        bool _jump;                    // a new choice goes straight to its speed
        readonly int[] _ignored = new int[2];

        /// <summary>
        /// Dell's manual mode (0) turns on the turbo light on F1, so the curves normally run on top of Balanced:
        /// the BIOS keeps regulating and the curve only adds speed. Manual mode is used only if the user accepts it.
        /// </summary>
        public bool Manual;

        /// <summary>Dell's quietest mode, 0 = this laptop does not have it.</summary>
        byte Quiet { get { byte q = (byte)(_hw.BalancedProfile == 0x97 ? 0x96 : 0xA3); return _hw.Profiles.Contains(q) ? q : (byte)0; } }

        /// <summary>Real top speeds, measured or listed by the BIOS, 0 = not known. With them the app notices fans that ignore the curve.</summary>
        public readonly int[] TopRpm = new int[2];
        /// <summary>The numbers of the m15 R7 were seen on a real one: over 5000 RPM from 80%, and around 4200 when the BIOS decides alone.</summary>
        public bool M15R7 = true;
        int IgnoredFrom { get { return M15R7 ? 80 : 95; } }
        int IgnoredUnder(int i) { return M15R7 ? 4400 : TopRpm[i] * 8 / 10; }

        // The test of the top speed
        const int TestMin = 8, TestMax = 24, TestCalm = 5; // readings
        bool _test, _testAlone;
        int _testAt, _testCalm;
        readonly int[] _best = new int[2];
        Timer _timer;
        int _busy;

        public event Action<Snapshot> Updated;
        public bool CurvesOn { get { lock (_lock) return _on; } }
        public IThermal Hardware { get { return _hw; } }

        public FanEngine(IThermal hw, Func<string> conflict, string markerPath)
        {
            _hw = hw; _conflict = conflict; _marker = markerPath;
        }

        /// <summary>If a previous run died while driving the fans, hand them back to the BIOS.</summary>
        public bool RecoverIfNeeded()
        {
            if (_marker == null || !File.Exists(_marker)) return false;
            if (_conflict() == null) Release(_hw, _hw.BalancedProfile);
            File.Delete(_marker);
            return true;
        }

        public void Start(int periodMs)
        {
            _timer = new Timer(delegate
            {
                if (Interlocked.Exchange(ref _busy, 1) == 1) return;
                try { Tick(); } finally { Interlocked.Exchange(ref _busy, 0); }
            }, null, 0, _period = periodMs);
        }

        public void SetPeriod(int ms) { _period = ms; if (_timer != null) _timer.Change(ms, ms); }
        void Soon() { if (_timer != null) _timer.Change(0, _period); }

        /// <summary>Turns curve control on, or swaps the curves if it already is.</summary>
        public void UseCurves(IEnumerable<CurvePoint> cpu, IEnumerable<CurvePoint> gpu, string tag = null)
        {
            lock (_lock)
            {
                string other = _conflict();
                if (other != null) throw new HardwareException(other);
                _test = false; // whatever was picked now wins over the test
                _curves[0] = Curve.Clean(cpu); _curves[1] = Curve.Clean(gpu); _tag = tag;
                _emergency = false; // a new choice starts clean; the next reading turns it on again if it is still too hot
                byte drive = Manual ? (byte)0 : _hw.BalancedProfile;
                _jump = true; _calm = 0; _heldTemp[0] = _heldTemp[1] = 0;
                if (_on && (_driving == 0) == Manual) { Soon(); return; }
                byte now = _hw.ReadProfile();
                _restore = now != 0 && _hw.Profiles.Contains(now) ? now : _hw.BalancedProfile;
                // Both sensors must answer before the BIOS is relieved of the job.
                _hw.ReadTemp(0); _hw.ReadTemp(1);
                if (_marker != null) File.WriteAllText(_marker, _restore.ToString());
                _settle = 0;
                _applied[0] = _applied[1] = -1;
                _failures = 0; _emergency = false;
                // Through Balanced, so manual control does not start from the extra power of Performance.
                _ignored[0] = _ignored[1] = 0; _driving = drive;
                try { if (now != 0 && now != _hw.BalancedProfile) _hw.SetProfile(_hw.BalancedProfile); if (now != drive) _hw.SetProfile(drive); _on = true; Soon(); }
                catch { StopLocked(); throw; }
            }
        }

        /// <summary>
        /// Runs both fans at 100% until they stop getting faster, and then goes back to what there was. 100% is the most the app ever asks for:
        /// the BIOS takes higher numbers, but nobody promises that the fans can live with them.
        /// </summary>
        public void StartTest()
        {
            lock (_lock)
            {
                if (_test) return;
                bool alone = !_on;
                if (alone) { var full = new[] { new CurvePoint(Curve.MinT, 100), new CurvePoint(Curve.MaxT, 100) }; UseCurves(full, full, _tag); }
                _test = true; _testAlone = alone; _testAt = _testCalm = 0; _best[0] = _best[1] = 0;
            }
        }

        /// <summary>Stops the test early and puts back what there was. Returns whether that worked.</summary>
        public bool StopTest()
        {
            lock (_lock)
            {
                if (!_test) return true;
                _test = false; _jump = true;
                return !_testAlone || StopLocked();
            }
        }

        void Test(Snapshot s)
        {
            bool faster = false;
            for (int i = 0; i < 2; i++) if (s.Rpm[i] > _best[i]) { faster |= s.Rpm[i] > _best[i] * 1.01; _best[i] = s.Rpm[i]; }
            _testAt++; _testCalm = faster ? 0 : _testCalm + 1; s.TestedFor = _testAt;
            if (_testAt < TestMax && (_testAt < TestMin || _testCalm < TestCalm)) return;
            s.Best = (int[])_best.Clone();
            if (!StopTest()) s.Message = "The BIOS did not take the fans back after the test. They were left at full speed. Please restart the laptop.";
        }

        /// <summary>Lets the BIOS drive the fans with one of its own modes.</summary>
        public void UseBios(byte profile)
        {
            lock (_lock)
            {
                string other = _conflict();
                if (other != null) throw new HardwareException(other);
                _on = _test = false;
                if (!Release(_hw, profile)) throw new HardwareException("The BIOS did not accept the mode. The fans were left at full speed. Please restart the laptop.");
                ClearMarker();
            }
        }

        public void Stop() { lock (_lock) if (_on) StopLocked(); }

        bool StopLocked()
        {
            _on = _test = _emergency = false;
            if (!Release(_hw, _restore == 0 ? _hw.BalancedProfile : _restore)) return false;
            ClearMarker();
            return true;
        }

        void ClearMarker() { if (_marker != null) try { File.Delete(_marker); } catch (IOException) { } }

        /// <summary>Profile first: that is the step that makes the BIOS regulate again.</summary>
        public static bool Release(IThermal hw, byte profile)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    hw.SetProfile(profile);
                    try { hw.SetBoost(0, 0); hw.SetBoost(1, 0); } catch (HardwareException) { }
                    return true;
                }
                catch (HardwareException) { Thread.Sleep(100); }
            }
            // The mode would not change: leave the fans loud rather than slow.
            for (int i = 0; i < 2; i++) try { hw.SetBoost(i, 100); } catch (HardwareException) { }
            return false;
        }

        public void Tick()
        {
            var s = new Snapshot();
            lock (_lock)
            {
                try
                {
                    for (int i = 0; i < 2; i++) { s.Temp[i] = _hw.ReadTemp(i); s.Rpm[i] = _hw.ReadRpm(i); }
                    s.Profile = _hw.ReadProfile(); s.Turbo = _hw.ReadTurbo();
                    s.Valid = true;
                    if (_on) Drive(s);
                    _failures = 0;
                }
                catch (HardwareException e)
                {
                    if (_on && ++_failures >= MaxFailures)
                    {
                        s.Message = StopLocked()
                            ? "The BIOS stopped answering reliably, so it has control of the fans again."
                            : "The BIOS is not answering. The fans were left at full speed. Please restart the laptop.";
                    }
                    else if (!_on) s.Message = e.Message;
                }
                if (!_on) _test = false; s.Testing = _test;
                s.Curves = _on && !(_test && _testAlone); s.Emergency = _emergency; s.Tag = _tag;
                s.Orphan = s.Valid && !_on && s.Profile == 0 && _conflict() == null;
                for (int i = 0; i < 2; i++) s.Boost[i] = _on ? Math.Max(0, _applied[i]) : 0;
            }
            var h = Updated; if (h != null) h(s);
        }

        void Drive(Snapshot s)
        {
            // Some BIOS versions may still name the old mode right after the app itself changed it.
            if (s.Profile == _driving) _settle = 0;
            else if (_settle > 0 && s.Profile == _came) _settle--;
            else
            {
                // Fn key or another program picked a mode: respect it, without the extra speed the curve had added.
                _on = false; _emergency = false; ClearMarker();
                try { _hw.SetBoost(0, 0); _hw.SetBoost(1, 0); } catch (HardwareException) { }
                s.Message = "The power mode was changed outside the app, so the fan curve was turned off.";
                return;
            }
            if (++_ticks % 5 == 0)
            {
                string other = _conflict();
                if (other != null) { _on = false; _emergency = false; ClearMarker(); s.Message = other; s.Rival = true; return; }
            }
            if (_test) { Test(s); if (!_on) return; }
            else if (_driving != 0)
                for (int i = 0; i < 2; i++)
                {
                    _ignored[i] = _applied[i] >= IgnoredFrom && s.Rpm[i] < IgnoredUnder(i) ? _ignored[i] + 1 : 0;
                    if (_ignored[i] < IgnoredTicks) continue;
                    _on = false; _emergency = false; s.NoEffect = true;
                    if (Release(_hw, _hw.BalancedProfile)) ClearMarker();
                    return;
                }
            bool hot = s.Temp[0] >= EmergencyAt[0] || s.Temp[1] >= EmergencyAt[1];
            bool cool = s.Temp[0] <= EmergencyAt[0] - EmergencyExit && s.Temp[1] <= EmergencyAt[1] - EmergencyExit;
            if (hot) _emergency = true; else if (cool) _emergency = false;

            var target = new int[2];
            for (int i = 0; i < 2; i++)
            {
                double t = s.Temp[i];
                if (t >= _heldTemp[i]) _heldTemp[i] = t;
                else if (t < _heldTemp[i] - Hysteresis) _heldTemp[i] = t + Hysteresis;
                target[i] = _emergency || _test ? 100 : Curve.Eval(_curves[i], _heldTemp[i]);
            }
            bool changed = PickBase(Math.Max(target[0], target[1])); if (changed) s.Profile = _driving;
            for (int i = 0; i < 2; i++)
            {
                int next = _jump || _applied[i] < 0 || target[i] >= _applied[i] ? target[i] : Math.Max(target[i], _applied[i] - DownStep);
                // Rewritten now and then in case the firmware dropped it (for example after sleep).
                if (next != _applied[i] || changed || _ticks % 20 == 0) { _hw.SetBoost(i, next); _applied[i] = next; }
            }
            _jump = false;
        }

        /// <summary>Chooses the Dell mode under the curve. Going up to Balanced is immediate; going down to Quiet waits.</summary>
        bool PickBase(int most)
        {
            byte quiet = Quiet; if (_driving == 0 || quiet == 0) return false;
            _calm = most <= QuietUnder ? _calm + 1 : 0;
            bool now = _driving == quiet, want = _jump ? most < QuietStart : now ? most < QuietOver : _calm >= QuietCalm;
            if (want == now) return false;
            byte to = want ? quiet : _hw.BalancedProfile;
            _hw.SetProfile(to); _came = _driving; _driving = to; _settle = 2; _calm = 0;
            return true;
        }

        public void Dispose()
        {
            if (_timer != null) { var done = new ManualResetEvent(false); _timer.Dispose(done); done.WaitOne(3000); _timer = null; }
            Stop();
            _hw.Dispose();
        }

        static readonly string[] Rivals = { "alienfan-gui", "alienfan-cli", "alien-mon", "alienfx-mon", "AWCC.Service", "AWCCService", "AWCC" };

        /// <summary>Two programs must never drive the fans at once.</summary>
        public static string FindRival()
        {
            foreach (string name in Rivals)
            {
                var found = Process.GetProcessesByName(name);
                bool any = found.Length > 0;
                foreach (var p in found) p.Dispose();
                if (any) return name + " is still running, so it has the fans. It may be hidden next to the clock.";
            }
            return null;
        }

        /// <summary>Only when the user asks for it. Closing the window just hides alienfan, so the process is ended.</summary>
        public static void CloseRivals()
        {
            foreach (string name in Rivals)
                foreach (var p in Process.GetProcessesByName(name))
                    using (p)
                    {
                        try { p.Kill(); p.WaitForExit(4000); }
                        catch (InvalidOperationException) { } // already gone
                        catch (System.ComponentModel.Win32Exception e) { throw new HardwareException(name + " could not be closed: " + e.Message, e); }
                    }
        }
    }
}
