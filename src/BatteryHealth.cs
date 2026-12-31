using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Xml;

namespace M15Control
{
    /// <summary>What the battery says about itself. Only reads. 0 or -1 = it does not say.</summary>
    public sealed class BatteryHealth
    {
        public int Design, Full, Cycles;            // mWh when new, mWh now, times it was charged
        public int Watts;                           // mW: above 0 it charges, below 0 it is being used
        public bool Known, PluggedIn, Charging;     // PluggedIn is what the battery sees, not what Windows shows

        /// <summary>Percent of what it held when it was new.</summary>
        public int Percent { get { return Design > 0 && Full > 0 ? Math.Min(100, (int)Math.Round(Full * 100.0 / Design)) : -1; } }

        static string Wh(int mwh) { return (mwh / 1000.0).ToString("0.#", CultureInfo.InvariantCulture) + " Wh"; }
        public string Holds { get { return Full <= 0 ? "–" : Design > 0 ? Wh(Full) + " of " + Wh(Design) : Wh(Full); } }
        public string Count { get { return Cycles > 0 ? Cycles.ToString(CultureInfo.InvariantCulture) : "–"; } }
        public string Flow { get { string w = (Math.Abs(Watts) / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " W"; return !Known ? "–" : Watts > 200 ? "Charging, " + w : Watts < -200 ? "Using " + w : "Idle"; } }

        /// <summary>What the user should know, or what the health means. "charge" is the percent that Windows shows.</summary>
        public string Advice(int charge, out bool warn)
        {
            warn = false;
            if (Known && PluggedIn && charge >= 0 && charge < 50 && Watts <= 200)
            {
                warn = true;
                return Watts < -200 ? "The charger is connected, but the battery is still draining. The charger may be too weak or not recognized: check AC Adapter in the BIOS (F2)."
                    : "The charger is connected, but the battery is not charging. Check AC Adapter in the BIOS (F2), that you use the original charger, and that the BIOS has no charge limit.";
            }
            int p = Percent; if (p < 0) return "This battery does not say how much it held when it was new.";
            if (p < 60) { warn = true; return "It is worn out. It holds little more than half of what it did, so think about replacing it."; }
            return p < 80 ? "It shows its age, which is normal after some years." : "It is in good shape.";
        }

        static int I(ManagementBaseObject o, string name) { try { return o[name] == null ? 0 : Convert.ToInt32(o[name], CultureInfo.InvariantCulture); } catch (Exception) { return 0; } } // some drivers answer "unknown" as 0xFFFFFFFF, or not at all

        static bool Each(string table, Action<ManagementBaseObject> use)
        {
            bool any = false;
            try { using (var q = new ManagementObjectSearcher("root\\wmi", "SELECT * FROM " + table)) foreach (ManagementBaseObject o in q.Get()) using (o) { use(o); any = true; } }
            catch (ManagementException) { } catch (System.Runtime.InteropServices.COMException) { } catch (UnauthorizedAccessException) { }
            return any;
        }

        /// <summary>The sizes only change over weeks, so "old" lends them and only the flow is read again.</summary>
        public static BatteryHealth Read(BatteryHealth old)
        {
            var b = new BatteryHealth();
            b.Known = Each("BatteryStatus", o => { b.Watts += I(o, "ChargeRate") - I(o, "DischargeRate"); b.PluggedIn |= o["PowerOnline"] is bool && (bool)o["PowerOnline"]; b.Charging |= o["Charging"] is bool && (bool)o["Charging"]; });
            if (old != null && old.Full > 0) { b.Design = old.Design; b.Full = old.Full; b.Cycles = old.Cycles; return b; }
            Each("BatteryFullChargedCapacity", o => b.Full += I(o, "FullChargedCapacity")); Each("BatteryStaticData", o => b.Design += I(o, "DesignedCapacity")); Each("BatteryCycleCount", o => b.Cycles = Math.Max(b.Cycles, I(o, "CycleCount")));
            if (b.Design <= 0 || b.Full <= 0 || b.Cycles <= 0) FromReport(b);
            return b;
        }

        /// <summary>Windows' own battery report has the sizes even where the driver does not answer.</summary>
        static void FromReport(BatteryHealth b)
        {
            string file = Path.Combine(Path.GetTempPath(), "alienrig-battery-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), "/batteryreport /xml /output \"" + file + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
                {
                    p.StandardOutput.ReadToEndAsync(); if (!p.WaitForExit(20000)) { p.Kill(); return; }
                }
                if (File.Exists(file)) Parse(b, File.ReadAllText(file));
            }
            catch (System.ComponentModel.Win32Exception) { } catch (IOException) { } catch (UnauthorizedAccessException) { } catch (XmlException) { }
            finally { try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }

        public static void Parse(BatteryHealth b, string xml)
        {
            var d = new XmlDocument { XmlResolver = null }; using (var r = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 8 << 20 })) d.Load(r);
            Func<string, int> sum = name => d.GetElementsByTagName("Battery").Cast<XmlNode>().SelectMany(n => n.ChildNodes.Cast<XmlNode>()).Where(n => n.LocalName == name).Sum(n => { int v; return int.TryParse(n.InnerText.Trim(), out v) ? v : 0; });
            if (b.Design <= 0) b.Design = sum("DesignCapacity"); if (b.Full <= 0) b.Full = sum("FullChargeCapacity"); if (b.Cycles <= 0) b.Cycles = sum("CycleCount");
        }

        public static BatteryHealth Demo() { return new BatteryHealth { Design = 86000, Full = 68900, Cycles = 312, Watts = 41200, Known = true, PluggedIn = true, Charging = true }; }
    }
}
