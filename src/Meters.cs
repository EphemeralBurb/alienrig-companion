using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace M15Control
{
    /// <summary>Windows' own performance counters, by their English names in any language. Only reads.</summary>
    public sealed class Pdh : IDisposable
    {
        IntPtr _query; public bool Ready { get { return _query != IntPtr.Zero; } }
        public Pdh() { try { if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0) _query = IntPtr.Zero; } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { } }

        /// <summary>Zero = this computer does not have it.</summary>
        public IntPtr Add(string path) { IntPtr c; try { return Ready && PdhAddEnglishCounter(_query, path, IntPtr.Zero, out c) == 0 ? c : IntPtr.Zero; } catch (EntryPointNotFoundException) { return IntPtr.Zero; } }
        public bool Collect() { return Ready && PdhCollectQueryData(_query) == 0; }

        /// <summary>NaN = no reading yet.</summary>
        public double Value(IntPtr c) { uint type; Number v; return c != IntPtr.Zero && PdhGetFormattedCounterValue(c, 0x200, out type, out v) == 0 && v.Status <= 1 ? v.Value : double.NaN; }

        /// <summary>Every instance of a counter with a * in its path. The names can repeat.</summary>
        public List<KeyValuePair<string, double>> Values(IntPtr c)
        {
            var list = new List<KeyValuePair<string, double>>(); if (c == IntPtr.Zero) return list;
            int size = 0, count; if (PdhGetFormattedCounterArray(c, 0x200, ref size, out count, IntPtr.Zero) != 0x800007D2 || size <= 0) return list;
            IntPtr m = Marshal.AllocHGlobal(size);
            try
            {
                if (PdhGetFormattedCounterArray(c, 0x200, ref size, out count, m) != 0) return list;
                for (int i = 0; i < count; i++) { var it = (Item)Marshal.PtrToStructure(m + i * Marshal.SizeOf(typeof(Item)), typeof(Item)); if (it.V.Status <= 1) list.Add(new KeyValuePair<string, double>(Marshal.PtrToStringUni(it.Name) ?? "", it.V.Value)); }
            }
            finally { Marshal.FreeHGlobal(m); }
            return list;
        }
        public void Dispose() { if (Ready) PdhCloseQuery(_query); _query = IntPtr.Zero; }

        [StructLayout(LayoutKind.Explicit, Size = 16)] struct Number { [FieldOffset(0)] public uint Status; [FieldOffset(8)] public double Value; }
        [StructLayout(LayoutKind.Sequential)] struct Item { public IntPtr Name; public Number V; }
        [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)] static extern uint PdhOpenQuery(string source, IntPtr user, out IntPtr query);
        [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr c, uint format, out uint type, out Number v);
        [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")] static extern uint PdhGetFormattedCounterArray(IntPtr c, uint format, ref int size, out int count, IntPtr items);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
    }

    /// <summary>How busy the laptop is. -1 = no reading.</summary>
    public sealed class Load { public double Watts = -1, Cpu = -1, Gpu = -1; public long MemoryUsed, MemoryAll; public int Memory { get { return MemoryAll > 0 ? (int)Math.Round(MemoryUsed * 100.0 / MemoryAll) : -1; } } }

    public interface IMeter : IDisposable
    {
        /// <summary>The average since the last call. The graphics card costs more to ask, so only when it is shown.</summary>
        Load Read(bool gpu);
        /// <summary>Use of the graphics card by process, from the last Read.</summary>
        Dictionary<int, double> GpuBy { get; }
    }

    public sealed class WindowsMeter : IMeter
    {
        readonly Pdh _pdh = new Pdh(); readonly IntPtr _watts; Pdh _gpuPdh; IntPtr _gpu; long _idle, _busy; readonly object _lock = new object(); bool _closed;
        public Dictionary<int, double> GpuBy { get; private set; }
        public WindowsMeter() { GpuBy = new Dictionary<int, double>(); _watts = _pdh.Add("\\Energy Meter(RAPL_Package0_PKG)\\Power"); if (_watts != IntPtr.Zero) _pdh.Collect(); Cpu(); }

        double Cpu()
        {
            long idle, kernel, user; if (!GetSystemTimes(out idle, out kernel, out user)) return -1;
            long all = kernel + user, d = all - _busy, i = idle - _idle; bool first = _busy == 0; _busy = all; _idle = idle; // kernel time includes the idle time
            return first || d <= 0 ? -1 : Math.Max(0, Math.Min(100, 100.0 * (d - i) / d));
        }

        public Load Read(bool gpu)
        {
            lock (_lock)
            {
                var l = new Load(); if (_closed) return l; l.Cpu = Cpu();
                if (_watts != IntPtr.Zero && _pdh.Collect()) { double w = _pdh.Value(_watts); if (!double.IsNaN(w) && w > 0) l.Watts = w / 1000; } // it comes in milliwatts
                var m = new Memory { Size = 64 }; if (GlobalMemoryStatusEx(ref m)) { l.MemoryAll = (long)m.Total; l.MemoryUsed = (long)(m.Total - m.Free); }
                if (!gpu) { if (_gpuPdh != null) { _gpuPdh.Dispose(); _gpuPdh = null; GpuBy = new Dictionary<int, double>(); } return l; }
                if (_gpuPdh == null) { _gpuPdh = new Pdh(); _gpu = _gpuPdh.Add("\\GPU Engine(*)\\Utilization Percentage"); _gpuPdh.Collect(); return l; }
                if (_gpu == IntPtr.Zero || !_gpuPdh.Collect()) return l;
                Dictionary<int, double> by; l.Gpu = Sum(_gpuPdh.Values(_gpu), out by); GpuBy = by; return l;
            }
        }

        /// <summary>Like the Task Manager: the busiest part of the busiest card, in total and for each program. The names look like pid_4_luid_0x0_0x1_phys_0_eng_3_engtype_3D.</summary>
        public static double Sum(IEnumerable<KeyValuePair<string, double>> all, out Dictionary<int, double> by)
        {
            var engine = new Dictionary<string, double>(); by = new Dictionary<int, double>();
            foreach (var x in all)
            {
                int cut = x.Key.IndexOf("_luid_", StringComparison.Ordinal), pid; if (cut < 5 || !x.Key.StartsWith("pid_") || !int.TryParse(x.Key.Substring(4, cut - 4), out pid) || x.Value <= 0) continue;
                string e = x.Key.Substring(cut); double was; engine.TryGetValue(e, out was); engine[e] = was + x.Value; by.TryGetValue(pid, out was); by[pid] = Math.Min(100, Math.Max(was, x.Value));
            }
            return engine.Count == 0 ? 0 : Math.Min(100, engine.Values.Max());
        }

        public void Dispose() { lock (_lock) { _closed = true; _pdh.Dispose(); if (_gpuPdh != null) _gpuPdh.Dispose(); } }

        [StructLayout(LayoutKind.Sequential)] struct Memory { public int Size, Percent; public ulong Total, Free, A, B, C, D, E; }
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory m);
    }

    /// <summary>A processor that obeys its clock limit, for the tests.</summary>
    public sealed class FakeMeter : IMeter
    {
        public double Demand = 30, Gpu = 34; public Func<int> Limit; public bool NoWatts;
        public Dictionary<int, double> GpuBy { get; private set; }
        public FakeMeter() { GpuBy = new Dictionary<int, double> { { 11, 31 }, { 12, 3 } }; }
        /// <summary>What a load that asks for "demand" watts at 4.7 GHz uses under a limit.</summary>
        public static double At(double demand, int mhz) { return demand * Math.Pow((mhz <= 0 ? 4700 : Math.Min(4700, mhz)) / 4700.0, 2.4); }
        public Load Read(bool gpu) { return new Load { Watts = NoWatts ? -1 : At(Demand, Limit == null ? 0 : Limit()), Cpu = 42, Gpu = gpu ? Gpu : -1, MemoryUsed = 27L << 30, MemoryAll = 64L << 30 }; }
        public void Dispose() { }
    }

    /// <summary>
    /// Keeps the processor near a number of watts by moving its highest clock. The real limits of the processor (PL1 and PL2) can only be written with a driver
    /// in the core of Windows, so this one reacts: a peak lasts until the next readings.
    /// </summary>
    public sealed class WattHold
    {
        public const int Least = 1000; public int Watts; public readonly int Top; double _clock, _last; int _missing, _same;
        public WattHold(int top) { Top = top; _clock = top; }
        /// <summary>The highest clock to allow, 0 = no limit needed.</summary>
        public int Clock { get { int c = (int)Math.Round(_clock / 100) * 100; return c >= Top ? 0 : c; } }
        /// <summary>With no readings: the clock at which every core busy uses about these watts, from a processor that uses 115 W at its top.</summary>
        public static double Guess(int watts) { return Math.Max(Least, 4700 * Math.Pow(Math.Min(115, watts) / 115.0, 1 / 2.4)); }
        /// <summary>There are no readings, so the clock is a guess that stays the same.</summary>
        public bool Blind { get { return _missing >= 4; } }

        public int Next(double watts)
        {
            if (watts <= 0) { if (++_missing >= 4) _clock = Guess(Watts); return Clock; }
            _missing = 0; if (watts == _last && _same < 3) { _same++; return Clock; } _same = 0; _last = watts; // the same number again is an old reading, not a new one
            if (watts > Watts * 1.04) _clock = Math.Max(Least, _clock * Math.Min(0.96, Math.Pow(Watts / watts, 0.6)));
            else if (watts < Watts * 0.93 && _clock < Top) _clock = Math.Min(Top, _clock * Math.Min(1.06, Math.Pow(Watts / watts, 0.35)));
            return Clock;
        }
    }

    /// <summary>What a temperature or a charge looks like on the lights.</summary>
    public static class LiveInfo
    {
        static readonly int[] Heat = { 0x2060FF, 0x00C8E0, 0x20E040, 0xFFD000, 0xFF7000, 0xFF1008 };
        /// <summary>Blue at 40 degrees, green around 60, yellow around 75 and red from 95.</summary>
        public static int HeatColor(int t) { double at = Part(t) * (Heat.Length - 1); int i = Math.Min((int)at, Heat.Length - 2); return Effects.Mix(Heat[i], Heat[i + 1], at - i); }
        public static double Part(int t) { return Math.Max(0, Math.Min(1, (t - 40) / 55.0)); }
        public static int ChargeColor(int percent) { return percent <= 20 ? 0xFF1008 : percent <= 45 ? 0xFFB000 : 0x20E040; }

        /// <summary>Draws the readings over a frame. "heat": 1 = the row of numbers fills up, 2 = every key takes the color. "charge" fills the top row. -1 = no reading.</summary>
        public static int[] Over(int[] frame, int heat, int temp, bool charge, int percent)
        {
            if ((heat == 0 || temp < 0) && (!charge || percent < 0)) return frame;
            var f = (int[])frame.Clone();
            for (int i = 0; i < f.Length && i < Layout.Keys.Count; i++)
            {
                var k = Layout.Keys[i];
                if (charge && percent >= 0 && k.Y == 0) f[i] = Bar(k, percent / 100.0, ChargeColor(percent));
                else if (heat == 2 && temp >= 0) f[i] = HeatColor(temp);
                else if (heat == 1 && temp >= 0 && k.Y == 1) f[i] = Bar(k, Math.Max(0.06, Part(temp)), HeatColor(temp));
            }
            return f;
        }

        /// <summary>The key at the end of the bar is lit in part. The rest stay dark, so the length can be read.</summary>
        static int Bar(Key k, double part, int color) { double end = part * Layout.Width; return Effects.Mix(0x050506, color, Math.Max(0, Math.Min(1, (end - k.X) / k.W))); }
    }
}
