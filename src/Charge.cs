using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace M15Control
{
    /// <summary>How the BIOS charges the battery.</summary>
    public sealed class ChargeSetting
    {
        public const string Adaptive = "Adaptive", Standard = "Standard", Express = "Express", Ac = "PrimAcUse", Custom = "Custom";
        public string Mode { get; set; } public int Start { get; set; } public int Stop { get; set; }

        /// <summary>The BIOS accepts 50 to 95 to start and 55 to 100 to stop, at least 5 apart.</summary>
        public static ChargeSetting Limit(int stop) { stop = Math.Max(55, Math.Min(100, stop)); return new ChargeSetting { Mode = Custom, Stop = stop, Start = Math.Max(50, stop - 10) }; }
        public static string Name(string mode) { return mode == Ac ? "Primarily AC Use" : mode; }
        public override string ToString() { return Mode + (Start > 0 ? " " + Start + "-" + Stop : ""); }
    }

    /// <summary>One way to reach the battery setting of the BIOS.</summary>
    public interface ICharge
    {
        string Route { get; }
        ChargeSetting Read();               // the thresholds are read in every mode
        void Write(ChargeSetting s);        // HardwareException if the BIOS does not take it
    }

    public static class Charging
    {
        /// <summary>Null if this laptop offers no charge limit to Windows. "say" gets one line for each thing that was asked. Only reads.</summary>
        public static ICharge Find(Action<string> say)
        {
            foreach (var make in new Func<Action<string>, ICharge>[] { SmbiosCharge.Find, SysmanCharge.Find })
                try { var c = make(say); if (c != null) { say(c.Route + ": the charge limit can be used, now " + c.Read()); return c; } }
                catch (HardwareException e) { say(e.Message); }
            return null;
        }

        /// <summary>Writes, and reads it back: some BIOS versions accept a change and drop it.</summary>
        public static void Set(ICharge c, ChargeSetting s)
        {
            c.Write(s); var now = c.Read();
            if (now.Mode != s.Mode || s.Mode == ChargeSetting.Custom && (now.Stop != s.Stop || now.Start != s.Start)) throw new HardwareException("The BIOS did not keep the change. It says " + now + ".");
        }

        /// <summary>Moves the two ends so that they are 5 apart at every step.</summary>
        internal static void Move(ChargeSetting now, ChargeSetting to, Action<int> start, Action<int> stop)
        {
            if (to.Stop >= now.Start + 5) { if (now.Stop != to.Stop) stop(to.Stop); if (now.Start != to.Start) start(to.Start); }
            else { if (now.Start != to.Start) start(to.Start); if (now.Stop != to.Stop) stop(to.Stop); }
        }
    }

    /// <summary>Dell's own interface for BIOS settings, as documented by libsmbios and the Linux driver dell-laptop. The BIOS lists the settings it has in its SMBIOS table, and a WMI call reads and writes them.</summary>
    public sealed class SmbiosCharge : ICharge
    {
        const int Start = 0x349, Stop = 0x34A;
        static readonly Dictionary<string, int> Modes = new Dictionary<string, int> { { ChargeSetting.Custom, 0x343 }, { ChargeSetting.Adaptive, 0x342 }, { ChargeSetting.Standard, 0x346 }, { ChargeSetting.Ac, 0x341 }, { ChargeSetting.Express, 0x347 } };
        public struct Token { public int Where, Value; }

        [DllImport("kernel32.dll", SetLastError = true)] static extern int GetSystemFirmwareTable(uint provider, uint table, byte[] buffer, int size);

        readonly Dictionary<int, Token> _tokens; readonly ManagementObject _bios; int _size;
        public string Route { get { return "Dell SMBIOS"; } }
        SmbiosCharge(Dictionary<int, Token> t, ManagementObject bios) { _tokens = t; _bios = bios; }

        /// <summary>The settings in Dell's 0xDA tables: number, where it is stored, and the value that turns it on.</summary>
        public static Dictionary<int, Token> Parse(byte[] raw)
        {
            var all = new Dictionary<int, Token>(); int at = 8;
            while (at + 4 <= raw.Length)
            {
                int type = raw[at], size = raw[at + 1]; if (size < 4 || at + size > raw.Length) break;
                if (type == 0xDA) for (int i = at + 11; i + 6 <= at + size; i += 6) { int id = BitConverter.ToUInt16(raw, i); if (id != 0xFFFF && id != 0 && !all.ContainsKey(id)) all.Add(id, new Token { Where = BitConverter.ToUInt16(raw, i + 2), Value = BitConverter.ToUInt16(raw, i + 4) }); }
                at += size; while (at + 1 < raw.Length && (raw[at] != 0 || raw[at + 1] != 0)) at++; at += 2; // its texts end with two zeros
                if (type == 127) break;
            }
            return all;
        }

        public static ICharge Find(Action<string> say)
        {
            const uint rsmb = 0x52534D42; int size = GetSystemFirmwareTable(rsmb, 0, null, 0); if (size <= 0) { say("Dell SMBIOS: Windows gave no table"); return null; }
            var raw = new byte[size]; GetSystemFirmwareTable(rsmb, 0, raw, size); var t = Parse(raw);
            say("Dell SMBIOS: " + t.Count + " settings listed; battery: " + (string.Join(", ", Modes.Where(m => t.ContainsKey(m.Value)).Select(m => m.Key).Concat(new[] { Start, Stop }.Where(t.ContainsKey).Select(x => x == Start ? "start" : "stop"))) + " ").TrimStart());
            if (!t.ContainsKey(Modes[ChargeSetting.Custom]) || !t.ContainsKey(Start) || !t.ContainsKey(Stop)) return null;
            var found = new List<ManagementObject>();
            try { using (var q = new ManagementObjectSearcher("root\\wmi", "SELECT * FROM BFn")) found = q.Get().Cast<ManagementObject>().ToList(); }
            catch (ManagementException e) { say("Dell SMBIOS: no WMI access, " + e.Message.Trim()); }
            catch (COMException e) { say("Dell SMBIOS: no WMI access, " + e.Message.Trim()); }
            catch (UnauthorizedAccessException) { say("Dell SMBIOS: no WMI access, administrator needed"); }
            foreach (var bios in found)
            {
                var c = new SmbiosCharge(t, bios);
                foreach (int size2 in new[] { 32768, 4096 }) // the BIOS wants one of these two, and says no to the other
                    try { c._size = size2; c.Get(Stop); return c; } catch (HardwareException e) { say("Dell SMBIOS " + bios["InstanceName"] + " (" + size2 + "): " + e.Message); }
            }
            if (found.Count == 0) say("Dell SMBIOS: the settings are listed, but there is no WMI call for them");
            return null;
        }

        /// <summary>Class 0 reads and class 1 writes one setting. Returns its value.</summary>
        int Call(ushort kind, int token, int value)
        {
            var data = new byte[_size]; BitConverter.GetBytes(kind).CopyTo(data, 0); BitConverter.GetBytes(_tokens[token].Where).CopyTo(data, 4); BitConverter.GetBytes(value).CopyTo(data, 8);
            byte[] back;
            try
            {
                using (var type = new ManagementClass("root\\wmi", "BDat", null)) using (var box = type.CreateInstance()) using (var p = _bios.GetMethodParameters("DoBFn"))
                {
                    box["Bytes"] = data; p["Data"] = box;
                    using (var o = _bios.InvokeMethod("DoBFn", p, null)) back = (byte[])((ManagementBaseObject)o["Data"])["Bytes"];
                }
            }
            catch (Exception e) { throw new HardwareException("The BIOS did not answer: " + e.Message.Trim(), e); }
            if (back == null || back.Length < 36) throw new HardwareException("The BIOS gave a short answer.");
            int code = BitConverter.ToInt32(back, 20);
            if (code != 0) throw new HardwareException(code == -1 && kind == 1 ? "The BIOS refused the change. A BIOS password blocks it." : "The BIOS answered " + code + ".");
            return BitConverter.ToInt32(back, 24);
        }
        int Get(int token) { return Call(0, token, 0); }

        public ChargeSetting Read()
        {
            var s = new ChargeSetting { Mode = "", Start = Get(Start), Stop = Get(Stop) };
            foreach (var m in Modes) if (_tokens.ContainsKey(m.Value) && Get(m.Value) == _tokens[m.Value].Value) { s.Mode = m.Key; break; }
            return s;
        }

        public void Write(ChargeSetting s)
        {
            int mode; if (s.Mode == null || !Modes.TryGetValue(s.Mode, out mode) || !_tokens.ContainsKey(mode)) throw new HardwareException("This BIOS does not have the mode " + s.Mode + ".");
            if (s.Start >= 50 && s.Stop >= s.Start + 5 && s.Stop <= 100) Charging.Move(Read(), s, v => Call(1, Start, v), v => Call(1, Stop, v));
            Call(1, mode, _tokens[mode].Value);
        }
    }

    /// <summary>The newer list of BIOS settings, root\dcim\sysman. Dell puts it mostly in business laptops.</summary>
    public sealed class SysmanCharge : ICharge
    {
        const string Space = "root\\dcim\\sysman\\biosattributes", Main = "PrimaryBattChargeCfg", Start = "CustomChargeStart", Stop = "CustomChargeStop";
        public string Route { get { return "Dell BIOS attributes"; } }

        static string Value(string table, string name)
        {
            try { using (var q = new ManagementObjectSearcher(Space, "SELECT CurrentValue FROM " + table + " WHERE AttributeName='" + name + "'")) foreach (ManagementBaseObject o in q.Get()) using (o) return Convert.ToString(o["CurrentValue"], CultureInfo.InvariantCulture); }
            catch (ManagementException e) { throw new HardwareException("Dell BIOS attributes: not in this laptop (" + e.ErrorCode + ")", e); }
            catch (COMException e) { throw new HardwareException("Dell BIOS attributes: " + e.Message.Trim(), e); }
            catch (UnauthorizedAccessException e) { throw new HardwareException("Dell BIOS attributes: administrator needed", e); }
            return null;
        }
        static int Number(string name) { int v; return int.TryParse(Value("IntegerAttribute", name), out v) ? v : 0; }

        public static ICharge Find(Action<string> say)
        {
            string mode = Value("EnumerationAttribute", Main); int stop = Number(Stop); say("Dell BIOS attributes: battery mode " + (mode ?? "not listed") + ", stop " + stop);
            return mode != null && stop > 0 ? new SysmanCharge() : null;
        }

        public ChargeSetting Read() { return new ChargeSetting { Mode = Value("EnumerationAttribute", Main) ?? "", Start = Number(Start), Stop = Number(Stop) }; }

        static void Put(string name, string value)
        {
            try
            {
                using (var q = new ManagementObjectSearcher("root\\dcim\\sysman\\biosattributes", "SELECT * FROM BIOSAttributeInterface"))
                    foreach (ManagementObject o in q.Get()) using (o) using (var p = o.GetMethodParameters("SetAttribute"))
                    {
                        p["SecType"] = 0; p["SecHndCount"] = 0; p["SecHandle"] = new byte[] { 0 }; p["AttributeName"] = name; p["AttributeValue"] = value;
                        using (var r = o.InvokeMethod("SetAttribute", p, null)) { int code = Convert.ToInt32(r["Status"]); if (code != 0) throw new HardwareException(code == 3 ? "The BIOS refused the change. A BIOS password blocks it." : "The BIOS answered " + code + " to " + name + "."); }
                        return;
                    }
            }
            catch (ManagementException e) { throw new HardwareException("The BIOS did not answer: " + e.Message.Trim(), e); }
            catch (COMException e) { throw new HardwareException("The BIOS did not answer: " + e.Message.Trim(), e); }
            catch (UnauthorizedAccessException e) { throw new HardwareException("Windows did not allow the change.", e); }
            throw new HardwareException("This laptop does not let Windows change BIOS settings.");
        }

        public void Write(ChargeSetting s)
        {
            Put(Main, s.Mode); // the two ends only accept values while the mode is Custom
            if (s.Mode == ChargeSetting.Custom) Charging.Move(Read(), s, v => Put(Start, v.ToString(CultureInfo.InvariantCulture)), v => Put(Stop, v.ToString(CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>Holds the setting in memory, for the tests.</summary>
    public sealed class FakeCharge : ICharge
    {
        public ChargeSetting Now = new ChargeSetting { Mode = ChargeSetting.Adaptive, Start = 50, Stop = 90 }; public string Refuse; public bool Drops; public readonly List<string> Steps = new List<string>();
        public string Route { get { return "Simulated"; } }
        public ChargeSetting Read() { return new ChargeSetting { Mode = Now.Mode, Start = Now.Start, Stop = Now.Stop }; }
        void Ends(int start, int stop) { if (start < 50 || start > 95 || stop < 55 || stop > 100 || stop - start < 5) throw new HardwareException("The BIOS answered -1."); Now.Start = start; Now.Stop = stop; Steps.Add(start + "-" + stop); }
        public void Write(ChargeSetting s)
        {
            if (Refuse != null) throw new HardwareException(Refuse); if (Drops) return;
            if (s.Mode == ChargeSetting.Custom) Charging.Move(Read(), s, v => Ends(v, Now.Stop), v => Ends(Now.Start, v)); Now.Mode = s.Mode;
        }
    }
}
