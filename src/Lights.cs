using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace M15Control
{
    public class Key
    {
        public byte Light;      // its number in the saved designs, the same on every keyboard
        public byte[] Lights;   // the numbers in this controller; wide keys may have several
        public string Label;
        public double X, Y, W, H = 1;  // in key units
        public int Vk;          // Windows virtual key in the US layout, 0 when Windows does not report it
        public int Scan;        // place on the keyboard, the same in every language; 0x100 = extended key
    }

    /// <summary>
    /// US layouts. Light numbers come from T-Troll/alien-tools, devices.csv, from simoneanedda/alienware-rgb-studio for the 16 Area-51 and from
    /// youmidianzi/ymcc for the 18 Area-51, all MIT. See THIRD-PARTY-NOTICES.txt. Only the compact one was tried on a real laptop (m15 R7).
    /// </summary>
    public static class Layout
    {
        public static List<Key> Keys { get; private set; }
        public static double Width { get; private set; }
        public const double Height = 6;

        static Layout() { Use(Board.Compact, Boards.M15R7); }

        const string Fn = "0:Esc:27 1:F1:112 2:F2:113 3:F3:114 4:F4:115 5:F5:116 6:F6:117 7:F7:118 8:F8:119 9:F9:120 10:F10:121 11:F11:122 12:F12:123 13:Home:36 14:End:35 15:Del:46";
        const string Numbers = "20:`:192 21:1:49 22:2:50 23:3:51 24:4:52 25:5:53 26:6:54 27:7:55 28:8:56 29:9:57 30:0:48 31:-:189 32:=:187 34:Backspace:8:2";
        const string Top = "40:Tab:9:1.5 42:Q:81 43:W:87 44:E:69 45:R:82 46:T:84 47:Y:89 48:U:85 49:I:73 50:O:79 51:P:80 52:[:219 53:]:221 55:\\:220:1.5";
        const string Home = "60:Caps Lock:20:1.75 62:A:65 63:S:83 64:D:68 65:F:70 66:G:71 67:H:72 68:J:74 69:K:75 70:L:76 71:;:186 72:':222 74:Enter:13:2.25";
        const string Low = "80:Shift:160:2.25 83:Z:90 84:X:88 85:C:67 86:V:86 87:B:66 88:N:78 89:M:77 90:,:188 91:.:190 92:/:191";

        /// <summary>Called once, before the window is built.</summary>
        public static void Use(Board board, int keyboard)
        {
            var k = new List<Key>();
            bool area51 = keyboard == Boards.Area51 || keyboard == Boards.Area51Keys, big = keyboard == Boards.Area51Big, pad = board == Board.NumPad || board == Board.NumPadMacro;
            if (board != Board.Classic && !pad)
            {
                Width = 16;
                Row(k, 0, Fn); Row(k, 1, Numbers + " 19:Mic:0"); Row(k, 2, Top + " 16:Mute:173"); Row(k, 3, Home + " 18:Vol +:175");
                Row(k, 4, Low + " 94:Shift:161:1.75 114:↑:38 17:Vol −:174");
                Row(k, 5, "100:Ctrl:162:1.25 101:Fn:0 102:Win:91 104:Alt:164:1.25 106:Space:32:5.5 111:Alt:165 " + (area51 ? "112:Ctrl:163 109:Win:92" : "109:Win:92 112:Ctrl:163") + " 133:←:37 134:↓:40 135:→:39");
            }
            else
            {
                Width = pad ? 19 : 15;
                Row(k, 0, Fn, 0, 0.9375); Row(k, 1, Numbers); Row(k, 2, Top); Row(k, 3, Home);
                if (board == Board.NumPad)
                {
                    Row(k, 4, Low + " 94:Shift:161:1.75 114:↑:38");
                    Row(k, 5, "100:Ctrl:162:1.25 101:Fn:0 102:Win:91 104:Alt:164:1.25 106:Space:32:4.5 111:Alt:165 109:Win:92 " + (big ? "112:Copilot:0" : "112:Ctrl:163") + " 133:←:37 134:↓:40 135:→:39");
                }
                else
                {
                    Row(k, 4, Low + " 94:Shift:161:2.75");
                    Row(k, 5, "100:Ctrl:162:1.25 101:Fn:0 102:Win:91 104:Alt:164:1.25 106:Space:32:5.5 111:Alt:165 112:Ctrl:163");
                    Row(k, 5, "113:PgUp:33 114:↑:38 115:PgDn:34", 12, 1, 0.5); Row(k, 5.5, "133:←:37 134:↓:40 135:→:39", 12, 1, 0.5);
                }
                if (pad)
                {
                    Row(k, 0, big ? "16:Mute:173 17:Vol +:175 18:Vol −:174 19:Power:0" : board == Board.NumPad ? "16:Mute:173 17:Vol −:174 18:Vol +:175 19:Mic:0" : "16:A:0 17:B:0 18:C:0 19:D:0", 15);
                    Row(k, 1, "36:Num:144 37:/:111 38:*:106 39:-:109", 15);
                    Row(k, 2, "56:7:103 57:8:104 58:9:105", 15); Row(k, 2, "79:+:107", 18, 1, 2);
                    Row(k, 3, "76:4:100 77:5:101 78:6:102", 15);
                    Row(k, 4, "96:1:97 97:2:98 98:3:99", 15); Row(k, 4, "99:Enter:0", 18, 1, 2);
                    Row(k, 5, "116:0:96:2 118:.:110", 15);
                }
            }
            bool media = board != Board.NumPadMacro;
            foreach (Key x in k) { x.Scan = Scans.TryGetValue(x.Light, out x.Scan) && (media || x.Light < 16 || x.Light > 19) ? x.Scan : 0; x.Lights = More(x.Light, keyboard); }
            if (big) foreach (Key x in k) if (x.Light == 17) x.Scan = 0x130; else if (x.Light == 18) x.Scan = 0x12E; else if (x.Light == 112) x.Scan = 0;
            Keys = k;
        }

        /// <summary>
        /// Wide keys have a second light in some keyboards and in others that number is empty, so both are sent, except where the list is exact.
        /// </summary>
        static byte[] More(byte light, int keyboard)
        {
            if (keyboard == Boards.M15R7) return new[] { light };
            if (keyboard == Boards.Area51Big) return light == 19 ? new byte[0] : light == 99 ? new byte[] { 99, 119 } : new[] { light }; // 19 is the power button, which stays with the BIOS
            bool area51 = keyboard == Boards.Area51 || keyboard == Boards.Area51Keys;
            switch (light)
            {
                case 34: return area51 ? new byte[] { 35, 33 } : new byte[] { 34, 35 };
                case 55: return area51 ? new byte[] { 55, 54 } : new[] { light };
                case 60: return area51 ? new byte[] { 61, 59 } : new byte[] { 60, 61 };
                case 74: return area51 ? new byte[] { 74, 73 } : new[] { light };
                case 80: return area51 ? new byte[] { 81, 82 } : new byte[] { 80, 81 };
                case 99: return new byte[] { 99, 119 };
                case 102: return area51 ? new byte[] { 103 } : new byte[] { 102, 103 };
                case 106: return area51 ? new byte[] { 105, 107, 108, 110 } : new byte[] { 106, 105, 107, 108 };
                case 116: return new byte[] { 116, 117 };
                default: return new[] { light };
            }
        }

        static readonly Dictionary<byte, int> Scans = Codes(
            "0 1 1 3B 2 3C 3 3D 4 3E 5 3F 6 40 7 41 8 42 9 43 10 44 11 57 12 58 13 147 14 14F 15 153 16 120 17 12E 18 130 " +
            "20 29 21 2 22 3 23 4 24 5 25 6 26 7 27 8 28 9 29 A 30 B 31 C 32 D 34 E 36 45 37 135 38 37 39 4A " +
            "40 F 42 10 43 11 44 12 45 13 46 14 47 15 48 16 49 17 50 18 51 19 52 1A 53 1B 55 2B 56 47 57 48 58 49 " +
            "60 3A 62 1E 63 1F 64 20 65 21 66 22 67 23 68 24 69 25 70 26 71 27 72 28 74 1C 76 4B 77 4C 78 4D 79 4E " +
            "80 2A 83 2C 84 2D 85 2E 86 2F 87 30 88 31 89 32 90 33 91 34 92 35 94 36 96 4F 97 50 98 51 99 11C " +
            "100 1D 102 15B 104 38 106 39 109 15C 111 138 112 11D 113 149 114 148 115 151 116 52 118 53 133 14B 134 150 135 14D");
        static Dictionary<byte, int> Codes(string all)
        {
            var p = all.Split(' '); var d = new Dictionary<byte, int>();
            for (int i = 0; i < p.Length; i += 2) d[byte.Parse(p[i])] = Convert.ToInt32(p[i + 1], 16);
            return d;
        }

        /// <summary>"light:label:virtual key:width", separated by spaces.</summary>
        static void Row(List<Key> list, double row, string spec, double x = 0, double unit = 1, double height = 1)
        {
            string pending = null;
            foreach (string item in spec.Split(' '))
            {
                // "Caps Lock" and "Vol +" contain a space, so glue pieces back until the item is complete.
                pending = pending == null ? item : pending + " " + item;
                string[] p = pending.Split(':');
                int vk;
                if (p.Length < 3 || !int.TryParse(p[2], out vk)) continue;
                pending = null;
                double w = p.Length > 3 ? double.Parse(p[3], System.Globalization.CultureInfo.InvariantCulture) : unit;
                list.Add(new Key { Light = byte.Parse(p[0]), Label = p[1], Vk = vk, X = x, Y = row, W = w, H = height });
                x += w;
            }
        }
    }
    public interface IKeyboardLights : IDisposable
    {
        /// <summary>
        /// Colors are 0xRRGGBB, one per key, in Layout.Keys order. The brightness (0-100) travels inside the colors,
        /// because the keyboard ignores its own brightness command while an animation keeps sending frames.
        /// </summary>
        void SetKeys(int[] colors, int brightness, bool whole);
        /// <summary>The level the keyboard is really using (0-100), which Fn+F7 changes. -1 when it does not say.</summary>
        int ReadLevel();
        void StopBuiltInEffect();
        void SetBrightness(int percent);
        /// <summary>Short frames leave the Fn+F7 level alone. Known only for the keyboard of the m15 R7; the others always get whole ones.</summary>
        bool KeepsLevel { get; }
    }

    /// <summary>For keyboards lit in zones, which belong to the case light controller, and for looking at another model without sending anything.</summary>
    public sealed class NoLights : IKeyboardLights
    {
        public void SetKeys(int[] c, int b, bool whole) { }
        public int ReadLevel() { return -1; }
        public void StopBuiltInEffect() { }
        public void SetBrightness(int p) { }
        public bool KeepsLevel { get { return false; } }
        public void Dispose() { }
    }

    public sealed class FakeLights : IKeyboardLights
    {
        public readonly List<byte[]> Sent = new List<byte[]>();
        public bool Fail;
        void Add(List<byte[]> p) { if (Fail) throw new HardwareException("simulated failure"); Sent.Clear(); Sent.AddRange(p); Calls++; }
        public int Calls;
        public void SetKeys(int[] c, int b, bool whole) { Add(V5.Keys(c, b, whole)); }
        public volatile int Level = 100; // tests change it, as Fn+F7 would
        public int ReadLevel() { return Level; }
        public void StopBuiltInEffect() { Add(V5.StopEffect()); }
        public void SetBrightness(int p) { Level = p; Add(V5.Brightness(p)); }
        public bool KeepsLevel { get { return true; } }
        public void Dispose() { }
    }

    /// <summary>
    /// Packets for the per-key controller, as documented by T-Troll's AlienRGB SDK (MIT).
    /// A packet is 64 bytes: report id 0xCC, then the command.
    /// </summary>
    public static class V5
    {
        public const int Size = 64;
        static readonly byte[] Reset = { 0x94 }, Status = { 0x93 }, Loop = { 0x8C, 0x13 }, Update = { 0x8B, 0x01, 0xFF };

        internal static byte[] Packet(params byte[] command)
        {
            var b = new byte[Size];
            b[0] = 0xCC;
            Array.Copy(command, 0, b, 1, command.Length);
            return b;
        }

        public static byte[] AskLevel() { return Packet(Reset); }

        /// <summary>
        /// The answer to 0x94 carries the level after a 0x8B: 00, 80 or FF for the steps of Fn+F7.
        /// Not documented; found on the m15 R7 by comparing the answers with each press.
        /// </summary>
        public static int Level(byte[] answer) { return answer[0] == 0xCC && answer[1] == 0x94 && answer[20] == 0x8B ? (answer[21] * 100 + 127) / 255 : -1; }
        public static bool IsStatus(byte[] p) { return p[1] == 0x93; }

        /// <summary>
        /// A screen darkens the middle tones and an LED does not, so orange would look yellow and dark blue would look bright.
        /// This makes the keys look like the colors on screen.
        /// </summary>
        public static byte Led(int channel, int brightness = 100) { int c = channel & 255; return (byte)((c * c * Math.Max(0, Math.Min(100, brightness)) + 25499) / 25500); }

        /// <summary>The opposite, for drawing on screen how bright the keys look at a brightness level.</summary>
        public static double Look(int percent) { return Math.Sqrt(Math.Max(0, Math.Min(100, percent)) / 100.0); }

        public static List<byte[]> Keys(int[] all, int brightness = 100, bool whole = true)
        {
            // "Update" puts the keyboard back to the level of the app, undoing Fn+F7, which the keyboard handles by itself and reports to nobody.
            // Without it the keys still change and that level stays (tried on the m15 R7), so it is sent only when the app must win.
            var list = whole ? new List<byte[]> { Packet(Reset), Packet(Status) } : new List<byte[]>();
            AddColors(list, all, brightness);
            list.Add(Packet(Loop));
            if (whole) list.Add(Packet(Update));
            return list;
        }

        /// <summary>15 lights in each packet: number + 1, red, green, blue.</summary>
        internal static void AddColors(List<byte[]> list, int[] all, int brightness)
        {
            byte[] p = null; int at = Size;
            for (int i = 0; i < all.Length; i++)
                foreach (byte light in Layout.Keys[i].Lights)
                {
                    if (at + 4 > Size) { list.Add(p = Packet(0x8C, 0x02)); at = 4; }
                    p[at] = (byte)(light + 1);
                    p[at + 1] = Led(all[i] >> 16, brightness); p[at + 2] = Led(all[i] >> 8, brightness); p[at + 3] = Led(all[i], brightness);
                    at += 4;
                }
        }

        /// <summary>Stops the effect the keyboard runs on its own (such as the factory rainbow).</summary>
        public static List<byte[]> StopEffect()
        {
            return new List<byte[]> { Packet(Reset), Packet(Status), Packet(0x80, 0x01, 0xFE, 0x00, 0x00, 0x01, 0x01, 0x01), Packet(Update) };
        }

        public static List<byte[]> Brightness(int percent)
        {
            byte level = (byte)(Math.Max(0, Math.Min(100, percent)) * 255 / 100);
            return new List<byte[]> { Packet(Reset), Packet(Status), Packet(0x83, 0x38, 0x9C, level) };
        }
    }

    /// <summary>
    /// The 16 Area-51 has the same kind of controller with another sequence. This one is from simoneanedda/alienware-rgb-studio (MIT),
    /// whose author verified it on that laptop. Every frame is complete and sets the brightness, so nothing else is needed.
    /// </summary>
    public static class V5Area51
    {
        public static List<byte[]> Keys(int[] all, int brightness, bool custom)
        {
            var list = new List<byte[]>();
            if (custom) { list.Add(V5.Packet(0x8C, 0x10)); foreach (byte x in new byte[] { 1, 2, 5, 8, 9, 0x0E }) list.Add(V5.Packet(0x8C, 0x01, x)); }
            list.Add(V5.Packet(0x93));
            var on = new byte[180]; foreach (Key k in Layout.Keys) foreach (byte light in k.Lights) on[light] = 1;
            for (int part = 0; part < 3; part++) { byte[] p = V5.Packet(0x8C, (byte)(5 + part)); Array.Copy(on, part * 60, p, 4, 60); list.Add(p); }
            byte r = V5.Led(all[0] >> 16, brightness), g = V5.Led(all[0] >> 8, brightness), b = V5.Led(all[0], brightness);
            list.Add(V5.Packet(0x8C, 1, 1, 1, 0, 0, 1, 1, 1, 0, r, g, b, r, g, b, 1));
            V5.AddColors(list, all, brightness);
            list.Add(V5.Packet(0x8C, 0x13));
            list.Add(V5.Packet(0x8B, 0x01, 0xFF, 0, r, g, b)); list.Add(V5.Packet(0x83, 0x38, 0x9C, 0xFE)); // the brightness is already in the colors
            return list;
        }
    }

    public sealed class HidLights : IKeyboardLights
    {
        readonly SafeFileHandle _h;
        readonly object _lock = new object();
        readonly int _keyboard;
        readonly bool _area51;

        HidLights(SafeFileHandle h, int keyboard, bool area51) { _h = h; _keyboard = keyboard; _area51 = area51; }

        public bool KeepsLevel { get { return _keyboard == Boards.M15R7; } }

        public void SetKeys(int[] colors, int brightness, bool whole)
        {
            if (!_area51) { Send(V5.Keys(colors, brightness, whole)); return; }
            lock (_lock) Send(V5Area51.Keys(colors, brightness, Ask(V5.AskLevel())[2] == 0x8C));
        }

        /// <summary>The newer keyboard needs a moment before it answers.</summary>
        byte[] Ask(byte[] p)
        {
            var a = new byte[V5.Size]; a[0] = 0xCC;
            if (!HidD_SetFeature(_h, p, p.Length)) throw new HardwareException("The keyboard did not accept the lighting command (error " + Marshal.GetLastWin32Error() + ").");
            Thread.Sleep(15); HidD_GetFeature(_h, a, a.Length); return a;
        }

        public int ReadLevel()
        {
            if (!KeepsLevel) return -1;
            lock (_lock)
            {
                var ask = V5.AskLevel(); var a = new byte[V5.Size]; a[0] = 0xCC;
                return HidD_SetFeature(_h, ask, ask.Length) && HidD_GetFeature(_h, a, a.Length) ? V5.Level(a) : -1;
            }
        }
        public void StopBuiltInEffect() { if (!_area51) Send(V5.StopEffect()); }
        public void SetBrightness(int percent) { if (!_area51) Send(V5.Brightness(percent)); }
        public void Dispose() { lock (_lock) _h.Dispose(); }

        void Send(List<byte[]> packets)
        {
            lock (_lock)
            {
                foreach (byte[] p in packets)
                {
                    if (_area51 && V5.IsStatus(p)) { Ask(p); continue; }
                    if (!HidD_SetFeature(_h, p, p.Length)) throw new HardwareException("The keyboard did not accept the lighting command (error " + Marshal.GetLastWin32Error() + ").");
                    if (!V5.IsStatus(p)) continue;
                    var answer = new byte[V5.Size]; answer[0] = 0xCC;
                    HidD_GetFeature(_h, answer, answer.Length);
                }
            }
        }

        /// <summary>Opens only the per-key lighting interface of this keyboard. Null when it is not there.</summary>
        public static HidLights Open(int keyboard, bool area51)
        {
            var h = OpenDevice("vid_0d62&pid_" + keyboard.ToString("x4"), 0xFF89, 0x00CC, V5.Size, 0, "Windows did not allow access to the keyboard lights.");
            return h == null ? null : new HidLights(h, keyboard, area51);
        }

        /// <summary>The product id of a Darfon keyboard with lights for each key, or 0. Sends nothing.</summary>
        public static int Find()
        {
            string path = FindDevice("vid_0d62&pid_", 0xFF89, 0x00CC, V5.Size, 0); int id;
            if (path == null) return 0;
            return int.TryParse(path.Substring(path.IndexOf("vid_0d62&pid_", StringComparison.OrdinalIgnoreCase) + 13, 4), System.Globalization.NumberStyles.HexNumber, null, out id) ? id : 0;
        }

        internal static SafeFileHandle OpenDevice(string id, int page, int usage, int feature, int output, string denied)
        {
            string path = FindDevice(id, page, usage, feature, output);
            if (path == null) return null;
            var h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) { h.Dispose(); throw new HardwareException(denied); }
            return h;
        }

        static string FindDevice(string id, int page, int usage, int feature, int output)
        {
            Guid g; HidD_GetHidGuid(out g);
            IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
            try
            {
                for (int i = 0; ; i++)
                {
                    var d = new IfaceData(); d.cb = Marshal.SizeOf(typeof(IfaceData));
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d)) return null;
                    string path = Path(set, ref d);
                    if (path == null || path.IndexOf(id, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (IsLightInterface(path, page, usage, feature, output)) return path;
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }

        static bool IsLightInterface(string path, int page, int usage, int feature, int output)
        {
            using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                IntPtr p;
                if (h.IsInvalid || !HidD_GetPreparsedData(h, out p)) return false;
                Caps c; HidP_GetCaps(p, out c); HidD_FreePreparsedData(p);
                return c.UsagePage == page && c.Usage == usage && c.Feature == feature && c.Output == output;
            }
        }

        static string Path(IntPtr set, ref IfaceData d)
        {
            int n;
            SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out n, IntPtr.Zero);
            if (n <= 0) return null;
            IntPtr b = Marshal.AllocHGlobal(n);
            try
            {
                Marshal.WriteInt32(b, IntPtr.Size == 8 ? 8 : 6);
                return SetupDiGetDeviceInterfaceDetail(set, ref d, b, n, out n, IntPtr.Zero) ? Marshal.PtrToStringUni(IntPtr.Add(b, 4)) : null;
            }
            finally { Marshal.FreeHGlobal(b); }
        }

        [StructLayout(LayoutKind.Sequential)] struct IfaceData { public int cb; public Guid g; public int flags; public IntPtr r; }
        [StructLayout(LayoutKind.Sequential)]
        struct Caps
        {
            public ushort Usage, UsagePage, Input, Output, Feature;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort Nodes, A, B, C, D, E, F, G, H, I;
        }
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int n);
        [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int n);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr p);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr p, out Caps c);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
        [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref IfaceData o);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref IfaceData i, IntPtr d, int n, out int req, IntPtr x);
        [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr x, uint c, uint f, IntPtr t);
    }
}
