using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace M15Control
{
    /// <summary>What was changed for battery use. Saved to disk, so it can be undone even after a crash or a restart.</summary>
    public class BatteryState
    {
        public int Hz { get; set; }             // previous refresh rate, 0 = not changed
        public string Plan { get; set; }        // previous power plan
        public int SaverAt { get; set; }        // previous Energy Saver level, -1 = not changed
        public string CapPlan { get; set; }     // plan whose processor limits were changed
        public int[] CapWas { get; set; }       // previous values, in the order of BatterySaver.Caps, plugged in and on battery
        public int CapCpu { get; set; }         // the limit of versions before 0.3: turbo off and this clock
        public int[] CapSet { get; set; }       // the limits in use, in the order of BatterySaver.Caps, -1 = left alone
        public bool CapLive { get; set; }       // the clocks move all the time to hold the watts, so any value is this app's
        public int CapGpu { get; set; }
        public BatteryState() { SaverAt = -1; }

        /// <summary>The file is where other programs can write, so what does not make sense in it is dropped instead of reaching Windows.</summary>
        public BatteryState Fix()
        {
            Guid g; int n = BatterySaver.Caps.Length; if (Hz < 0 || Hz > 1000) Hz = 0; if (SaverAt < -1 || SaverAt > 100) SaverAt = -1; if (CapGpu < 0 || CapGpu > 5000) CapGpu = 0;
            if (Plan != null && !Guid.TryParse(Plan, out g)) { Plan = null; SaverAt = -1; }
            if (CapPlan != null && (!Guid.TryParse(CapPlan, out g) || CapWas == null || CapWas.Length != n * 2 || CapWas.Any(v => v < -1 || v > 20000) || CapSet != null && (CapSet.Length != n || CapSet.Any(v => v < -1 || v > 20000)))) { CapPlan = null; CapWas = CapSet = null; CapLive = false; }
            return this;
        }
    }

    public class BatteryOptions
    {
        public bool Hz60, Saver, Limit; public int CpuMhz = 1800, GpuMhz = 900; public string Boost = BoostMode.Full; public int BoostP = BoostMode.StartP, BoostE = BoostMode.StartE;
        public bool Hold;   // a clock that moves to stay under some watts

        /// <summary>What to write in BatterySaver.Caps, null = no limits. Low Power is the stronger one.</summary>
        public int[] Caps { get { return Limit ? new[] { 0, CpuMhz, CpuMhz } : Boost == BoostMode.Off ? new[] { 0, -1, -1 } : Boost == BoostMode.Cooler ? new[] { -1, BoostMode.CoolMhz, BoostMode.CoolMhz } : Boost == BoostMode.Custom ? new[] { -1, BoostE, BoostP } : BoostMode.Mhz(Boost) > 0 ? new[] { -1, BoostMode.Mhz(Boost), BoostMode.Mhz(Boost) } : null; } }
    }

    /// <summary>How far the processor may go above its base clock. The last few hundred MHz make most of the heat.</summary>
    public static class BoostMode
    {
        public const string Full = "full", Cooler = "cooler", Off = "off", Custom = "custom"; public const int CoolMhz = 3000, StartP = 3500, StartE = 2700, Low = 1000;
        public static readonly string[] All = { Full, Cooler, Off, Custom };
        /// <summary>"mhz:3500" = one top speed for every core, 0 = it is something else.</summary>
        public static int Mhz(string id) { int v; return id != null && id.StartsWith("mhz:") && int.TryParse(id.Substring(4), out v) && v >= Low && v <= 6000 ? v : 0; }
        public static bool Valid(string id) { return Array.IndexOf(All, id) >= 0 || Mhz(id) > 0; }
        public static string Ghz(int mhz) { return (mhz / 1000.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GHz"; }
        public static string Name(string id) { return Mhz(id) > 0 ? "Up to " + Ghz(Mhz(id)) : id == Custom ? "Custom" : id == Off ? "Off" : id == Cooler ? "Cooler" : "Full"; }
        public static string Hint(string id) { return Mhz(id) > 0 ? "Up to " + Ghz(Mhz(id)) + " on every core." : id == Custom ? "Your own top speed for the fast and the efficient cores." : id == Off ? "Stays at the base clock. The coolest and quietest, and heavy work takes clearly longer." : id == Cooler ? "Up to 3 GHz on every core. Much less heat, and you rarely notice it outside heavy work." : "As fast as Windows and Dell allow. The hottest."; }
    }

    public interface IPowerSystem
    {
        bool OnBattery { get; }
        int Charge { get; }         // percent, -1 when unknown
        int GetHz();                // built-in screen, 0 when it is off
        bool SetHz(int hz);
        Guid GetPlan();
        void SetPlan(Guid plan);
        int ReadDc(Guid plan, Guid group, Guid setting); // -1 when missing
        void WriteDc(Guid plan, Guid group, Guid setting, int value);
        int ReadAc(Guid plan, Guid group, Guid setting);
        void WriteAc(Guid plan, Guid group, Guid setting, int value);
        /// <summary>Highest graphics clock in MHz, 0 = no limit. Returns what went wrong, or null.</summary>
        string LimitGpu(int mhz);
    }

    /// <summary>
    /// Applies the chosen savings when the charger is unplugged and puts back what was there when it returns.
    /// Something the user changed by hand in the meantime is left alone.
    /// </summary>
    public sealed class BatterySaver
    {
        public const int LowHz = 60;
        public static readonly Guid Balanced = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
        public static readonly Guid SaverGroup = new Guid("de830923-a562-41af-a086-e3a2c6bad2da"), SaverLevel = new Guid("e69653ca-cf7f-4f05-aa73-cb833fa90ad4");
        public static readonly Guid CpuGroup = new Guid("54533251-82be-4824-96c1-47b60b740d00"), TurboMode = new Guid("be337238-0d82-4146-a960-4f3749d470c7");

        /// <summary>Turbo mode, then the highest clock of the efficient and of the fast cores.</summary>
        public static readonly Guid[] Caps = { TurboMode, new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e100"), new Guid("75b0ae3f-bce0-45a7-8c89-c9611c25e101") };

        /// <summary>Why the GPU limit is not working, or null.</summary>
        public string GpuProblem { get; private set; }

        readonly IPowerSystem _sys;
        readonly Action<BatteryState> _save;
        readonly object _lock = new object();
        bool _closed;
        public BatteryState State { get; private set; }

        /// <summary>"save" runs before each change, so nothing is lost if the app dies.</summary>
        public BatterySaver(IPowerSystem sys, BatteryState state, Action<BatteryState> save) { _sys = sys; State = (state ?? new BatteryState()).Fix(); _save = save; }

        int[] Mine { get { return State.CapSet ?? new[] { 0, State.CapCpu, State.CapCpu }; } }
        static bool Same(int[] a, int[] b) { for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false; return true; }

        int _live;
        /// <summary>The clock for one kind of cores: the lower of the fixed limit and the one that holds the watts. The efficient cores get three quarters.</summary>
        int Now(int i, int fixed_) { int live = i == 0 ? 0 : i == 1 ? _live * 3 / 4 / 100 * 100 : _live; return fixed_ < 0 ? live : live == 0 ? fixed_ : Math.Min(fixed_, live); }

        /// <summary>Moves the clock that holds the watts, 0 = not needed now. Only while Sync has it on, and never on a plan picked meanwhile.</summary>
        public bool Tune(int mhz)
        {
            lock (_lock)
            {
                _live = mhz; if (_closed || !State.CapLive || State.CapPlan == null) return false;
                var p = new Guid(State.CapPlan); if (_sys.GetPlan() != p) return false;
                for (int i = 1; i < Caps.Length; i++) { int v = Now(i, State.CapSet[i]); if (State.CapWas[i * 2] >= 0) _sys.WriteAc(p, CpuGroup, Caps[i], v); if (State.CapWas[i * 2 + 1] >= 0) _sys.WriteDc(p, CpuGroup, Caps[i], v); }
                _sys.SetPlan(p); return true;
            }
        }

        void save() { if (_save != null) _save(State); }

        /// <summary>Undoes everything and ignores later calls. For when the app closes.</summary>
        public void Close() { lock (_lock) { if (_closed) return; try { Sync(new BatteryOptions(), false); } finally { _closed = true; } } }

        /// <summary>Makes the laptop match the switches. "woke" is for after sleep, when Windows may have gone back to the usual refresh rate.</summary>
        public void Sync(BatteryOptions o, bool battery, bool woke = false)
        {
            lock (_lock)
            {
                if (_closed) return;
                bool hz = battery && o.Hz60, saver = battery && o.Saver;
                int[] caps = o.Caps ?? (o.Hold ? new[] { -1, -1, -1 } : null); bool cpuCap = caps != null; if (!o.Hold) _live = 0;
                int gpuCap = o.Limit ? o.GpuMhz : 0;

                if (hz && State.Hz == 0)
                {
                    int now = _sys.GetHz();
                    if (now > LowHz) { State.Hz = now; save(); if (!_sys.SetHz(LowHz)) { State.Hz = 0; save(); } }
                }
                else if (hz && woke) { if (_sys.GetHz() == State.Hz) _sys.SetHz(LowHz); }
                else if (!hz && State.Hz != 0)
                {
                    int now = _sys.GetHz();
                    // Screen off (lid closed): keep the old value and try again on the next change.
                    if (now != 0 && (now != LowHz || _sys.SetHz(State.Hz))) { State.Hz = 0; save(); }
                }

                if (State.CapGpu != gpuCap)
                {
                    int old = State.CapGpu;
                    if (gpuCap != 0) { State.CapGpu = gpuCap; save(); }
                    GpuProblem = _sys.LimitGpu(gpuCap);
                    if (GpuProblem == null) State.CapGpu = gpuCap; else State.CapGpu = old;
                    save();
                }

                // Processor limits belong to a plan, so they are undone before the plan changes and redone after.
                bool planChanges = saver != (State.Plan != null);
                if (State.CapPlan != null && (!cpuCap || planChanges || !Same(Mine, caps) || State.CapLive != o.Hold || _sys.GetPlan() != new Guid(State.CapPlan)))
                {
                    var p = new Guid(State.CapPlan); var set = Mine;
                    for (int i = 0; i < Caps.Length; i++)
                    {
                        bool moved = State.CapLive && i > 0; if (set[i] < 0 && !moved) continue;
                        int mine = set[i], ac = State.CapWas[i * 2], dc = State.CapWas[i * 2 + 1];
                        if (ac >= 0 && (moved || _sys.ReadAc(p, CpuGroup, Caps[i]) == mine)) _sys.WriteAc(p, CpuGroup, Caps[i], ac);
                        if (dc >= 0 && (moved || _sys.ReadDc(p, CpuGroup, Caps[i]) == mine)) _sys.WriteDc(p, CpuGroup, Caps[i], dc);
                    }
                    if (_sys.GetPlan() == p) _sys.SetPlan(p);
                    State.CapPlan = null; State.CapWas = State.CapSet = null; State.CapLive = false; save();
                }
                if (saver && State.Plan == null)
                {
                    State.Plan = _sys.GetPlan().ToString();
                    int level = _sys.ReadDc(Balanced, SaverGroup, SaverLevel);
                    State.SaverAt = level >= 0 && level < 100 ? level : -1;
                    save();
                    if (State.SaverAt >= 0) _sys.WriteDc(Balanced, SaverGroup, SaverLevel, 100);
                    _sys.SetPlan(Balanced);
                }
                else if (!saver && State.Plan != null)
                {
                    if (State.SaverAt >= 0) _sys.WriteDc(Balanced, SaverGroup, SaverLevel, State.SaverAt);
                    if (_sys.GetPlan() == Balanced) _sys.SetPlan(new Guid(State.Plan));
                    State.Plan = null; State.SaverAt = -1; save();
                }
                if (cpuCap && State.CapPlan == null)
                {
                    Guid p = _sys.GetPlan();
                    var was = new int[Caps.Length * 2];
                    for (int i = 0; i < Caps.Length; i++) { was[i * 2] = _sys.ReadAc(p, CpuGroup, Caps[i]); was[i * 2 + 1] = _sys.ReadDc(p, CpuGroup, Caps[i]); }
                    State.CapPlan = p.ToString(); State.CapWas = was; State.CapSet = caps; State.CapLive = o.Hold; State.CapCpu = o.CpuMhz; save();
                    for (int i = 0; i < Caps.Length; i++)
                    {
                        bool moves = o.Hold && i > 0; if (caps[i] < 0 && !moves) continue; int mine = moves ? Now(i, caps[i]) : caps[i];
                        if (was[i * 2] >= 0) _sys.WriteAc(p, CpuGroup, Caps[i], mine);
                        if (was[i * 2 + 1] >= 0) _sys.WriteDc(p, CpuGroup, Caps[i], mine);
                    }
                    _sys.SetPlan(p);
                }
            }
        }
    }

    public sealed class FakePower : IPowerSystem
    {
        public bool Battery; public int Hz = 240; public Guid Plan = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        public readonly Dictionary<string, int> Dc = new Dictionary<string, int>();
        public bool OnBattery { get { return Battery; } }
        public int Charge { get { return 82; } }
        public int GetHz() { return Hz; }
        public bool SetHz(int hz) { Hz = hz; return true; }
        public Guid GetPlan() { return Plan; }
        public void SetPlan(Guid p) { Plan = p; }
        public int Gpu; public string GpuError;
        public string LimitGpu(int mhz) { if (GpuError != null) return GpuError; Gpu = mhz; return null; }
        public int ReadAc(Guid p, Guid g, Guid s) { int v; return Dc.TryGetValue("ac/" + K(p, s), out v) ? v : 0; }
        public void WriteAc(Guid p, Guid g, Guid s, int v) { Dc["ac/" + K(p, s)] = v; }
        static string K(Guid p, Guid s) { return p + "/" + s; }
        public int ReadDc(Guid p, Guid g, Guid s) { int v; return Dc.TryGetValue(K(p, s), out v) ? v : s == BatterySaver.TurboMode ? 3 : 20; }
        public void WriteDc(Guid p, Guid g, Guid s, int v) { Dc[K(p, s)] = v; }
    }

    /// <summary>Documented Windows calls only: power plans and display modes.</summary>
    public sealed class WindowsPower : IPowerSystem
    {
        static string _panel;

        /// <summary>The name of the built-in screen, such as BOE0A88. Windows knows it by the way it is connected; external monitors are never touched.</summary>
        static string Panel()
        {
            if (_panel != null) return _panel;
            try
            {
                using (var search = new System.Management.ManagementObjectSearcher("root\\wmi", "SELECT InstanceName, VideoOutputTechnology FROM WmiMonitorConnectionParams WHERE Active = TRUE"))
                    foreach (System.Management.ManagementObject m in search.Get()) using (m)
                    {
                        uint how = Convert.ToUInt32(m["VideoOutputTechnology"]); var name = ((string)m["InstanceName"]).Split('\\');
                        if ((how == 0x80000000 || how == 11 || how == 13 || how == 6) && name.Length > 1) return _panel = name[1]; // internal, embedded DisplayPort, embedded UDI, LVDS
                    }
            }
            catch (System.Management.ManagementException) { }
            return null; // closed lid, or Windows does not say; asked again next time
        }

        public bool OnBattery { get { return System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline; } }

        public int Charge { get { float p = System.Windows.Forms.SystemInformation.PowerStatus.BatteryLifePercent; return p >= 0 && p <= 1 ? (int)Math.Round(p * 100) : -1; } }

        static string PanelDevice()
        {
            string panel = Panel(); if (panel == null) return null;
            for (int i = 0; ; i++)
            {
                var d = new Display(); d.cb = Marshal.SizeOf(typeof(Display));
                if (!EnumDisplayDevices(null, i, ref d, 0)) return null;
                if ((d.State & 1) == 0) continue;
                for (int m = 0; ; m++)
                {
                    var mon = new Display(); mon.cb = Marshal.SizeOf(typeof(Display));
                    if (!EnumDisplayDevices(d.Name, m, ref mon, 0)) break;
                    if ((mon.State & 1) != 0 && mon.Id.IndexOf(panel, StringComparison.OrdinalIgnoreCase) >= 0) return d.Name;
                }
            }
        }

        static bool Current(string device, out Mode m)
        {
            m = new Mode(); m.Size = (short)Marshal.SizeOf(typeof(Mode));
            return device != null && EnumDisplaySettings(device, -1, ref m);
        }

        public int GetHz() { Mode m; return Current(PanelDevice(), out m) ? m.Hz : 0; }

        public bool SetHz(int hz)
        {
            string device = PanelDevice(); Mode m;
            if (!Current(device, out m)) return false;
            if (m.Hz == hz) return true;
            m.Hz = hz; m.Fields = 0x40000 | 0x80000 | 0x100000 | 0x400000; // depth, width, height, refresh rate
            // Test first. The change is not written as the permanent setting, so a restart also undoes it.
            return ChangeDisplaySettingsEx(device, ref m, IntPtr.Zero, 2, IntPtr.Zero) == 0
                && ChangeDisplaySettingsEx(device, ref m, IntPtr.Zero, 0, IntPtr.Zero) == 0;
        }

        public Guid GetPlan()
        {
            IntPtr p; Check(PowerGetActiveScheme(IntPtr.Zero, out p));
            try { return (Guid)Marshal.PtrToStructure(p, typeof(Guid)); } finally { LocalFree(p); }
        }
        public void SetPlan(Guid plan) { Check(PowerSetActiveScheme(IntPtr.Zero, ref plan)); }
        public int ReadDc(Guid plan, Guid group, Guid setting) { uint v; return PowerReadDCValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, out v) == 0 ? (int)v : -1; }
        public void WriteDc(Guid plan, Guid group, Guid setting, int value) { Check(PowerWriteDCValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, (uint)value)); }

        public int ReadAc(Guid plan, Guid group, Guid setting) { uint v; return PowerReadACValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, out v) == 0 ? (int)v : -1; }
        public void WriteAc(Guid plan, Guid group, Guid setting, int value) { Check(PowerWriteACValueIndex(IntPtr.Zero, ref plan, ref group, ref setting, (uint)value)); }

        /// <summary>
        /// Laptop drivers may not allow a limit in watts, but they take a highest clock, which lowers the power too.
        /// It uses NVIDIA's own tool, and a restart also removes the limit.
        /// </summary>
        public string LimitGpu(int mhz)
        {
            string tool = System.IO.Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
            if (!System.IO.File.Exists(tool)) return "NVIDIA's nvidia-smi tool is missing.";
            var i = new System.Diagnostics.ProcessStartInfo(tool, mhz == 0 ? "-rgc" : "-lgc 210," + mhz) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            using (var p = System.Diagnostics.Process.Start(i))
            {
                var text = p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(8000)) { p.Kill(); return "The NVIDIA driver did not answer."; }
                return p.ExitCode == 0 ? null : text.Result.Trim().Replace("\r\n", " ");
            }
        }

        static void Check(uint error) { if (error != 0) throw new HardwareException("Windows did not accept the power setting (error " + error + ")."); }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Mode
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
            public short Spec, Driver, Size, Extra;
            public int Fields, X, Y, Orientation, FixedOutput;
            public short Color, Duplex, YRes, TrueType, Collate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form;
            public short LogPixels;
            public int Bpp, Width, Height, Flags, Hz, A, B, C, D, E, F, G, H;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct Display
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Text;
            public int State;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Key;
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevices(string n, int i, ref Display d, int f);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettings(string n, int i, ref Mode m);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsEx(string n, ref Mode m, IntPtr w, int flags, IntPtr p);
        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr k, out IntPtr g);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr k, ref Guid g);
        [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(IntPtr k, ref Guid p, ref Guid s, ref Guid v, out uint i);
        [DllImport("powrprof.dll")] static extern uint PowerWriteDCValueIndex(IntPtr k, ref Guid p, ref Guid s, ref Guid v, uint i);
        [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr k, ref Guid p, ref Guid s, ref Guid v, out uint i);
        [DllImport("powrprof.dll")] static extern uint PowerWriteACValueIndex(IntPtr k, ref Guid p, ref Guid s, ref Guid v, uint i);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
    }
}
