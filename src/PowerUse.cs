using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;

namespace M15Control
{
    /// <summary>What Windows and the NVIDIA driver say about power. Only reads.</summary>
    public static class PowerUse
    {
        /// <summary>CPU fan and GPU fan in RPM, CPU and GPU in watts. -1 = no reading.</summary>
        public static int[] Read(IThermal hw)
        {
            var r = new[] { -1, -1, -1, -1 };
            try { r[0] = hw.ReadRpm(0); r[1] = hw.ReadRpm(1); } catch (HardwareException) { }
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT Power FROM Win32_PerfFormattedData_PowerMeterCounter_EnergyMeter WHERE Name='RAPL_Package0_PKG'"))
                    foreach (ManagementBaseObject o in q.Get()) r[2] = (int)(Convert.ToUInt64(o["Power"]) / 1000);
            }
            catch (ManagementException) { }
            string tool = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
            if (!File.Exists(tool)) return r;
            using (var p = Process.Start(new ProcessStartInfo(tool, "--query-gpu=power.draw --format=csv,noheader,nounits") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
            {
                var text = p.StandardOutput.ReadToEndAsync(); double w;
                if (!p.WaitForExit(5000)) p.Kill();
                else if (double.TryParse(text.Result.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out w)) r[3] = (int)Math.Round(w);
            }
            return r;
        }
    }

    /// <summary>Average readings of one Dell mode.</summary>
    public class ModeTest
    {
        public string Name;
        readonly List<int[]> _all = new List<int[]>();
        public void Add(int[] reading) { _all.Add(reading); }
        public int Average(int i) { var ok = _all.Where(x => x[i] >= 0).Select(x => x[i]).ToList(); return ok.Count == 0 ? -1 : (int)Math.Round(ok.Average()); }

        /// <summary>Within what the fans and the load wander on their own.</summary>
        public bool SameAs(ModeTest o)
        {
            int[] slack = { 150, 150, 4, 5 };
            return Enumerable.Range(0, 4).All(i => Average(i) < 0 || o.Average(i) < 0 || Math.Abs(Average(i) - o.Average(i)) <= slack[i]);
        }

        /// <summary>The first mode is the one the others are compared with.</summary>
        public static string Verdict(IList<ModeTest> all)
        {
            var same = all.Skip(1).Where(x => x.SameAs(all[0])).Select(x => x.Name).ToList(); var other = all.Skip(1).Where(x => !x.SameAs(all[0])).ToList();
            string s = "";
            if (other.Count > 0) s = "Different from " + all[0].Name + " (" + all[0].Numbers() + "): " + string.Join("; ", other.Select(x => x.Name + " " + x.Numbers())) + ". ";
            if (same.Count > 0) s += string.Join(", ", same) + (same.Count == 1 ? " makes" : " make") + " no difference with the current load.";
            return s.Trim();
        }

        string Numbers() { return Average(0) + "/" + Average(1) + " RPM, " + Average(2) + " W CPU, " + Average(3) + " W GPU"; }
        public override string ToString() { return Name + ": " + Numbers(); }
    }
}