using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace M15Control
{
    /// <summary>How the keyboard is lit and laid out.</summary>
    public enum Board { None, Compact, Classic, NumPad, NumPadMacro, Zones }

    /// <summary>USB product ids of the keyboards with one light for each key. All of them are made by Darfon (0D62).</summary>
    public static class Boards
    {
        public const int M15R7 = 0xDABC, Area51 = 0x1BBC, Area51Keys = 0x2BBC, Area51Big = 0x6ABC;
        static readonly Dictionary<int, Board> Known = new Dictionary<int, Board>
        {
            { M15R7, Board.Compact }, { 0xCABC, Board.Compact }, { 0xD2B0, Board.Compact }, { 0xD2B1, Board.Compact }, { Area51, Board.Compact },
            { Area51Keys, Board.Compact }, { 0xCCBC, Board.Compact }, { Area51Big, Board.NumPad },
            { 0x0A1C, Board.Classic }, { 0x1A1C, Board.NumPadMacro }, { 0x2A1C, Board.NumPadMacro },
            { 0xAAB0, Board.NumPad }, { 0xBAB0, Board.NumPad }, { 0xAAB1, Board.NumPad }
        };

        /// <summary>None = this keyboard is not documented.</summary>
        public static Board Of(int keyboard) { Board b; return Known.TryGetValue(keyboard, out b) ? b : Board.None; }
    }

    /// <summary>What the app knows about one laptop. Only what a public source or a test confirms goes in here.</summary>
    public class Model
    {
        public string Id, Name;
        /// <summary>Found inside the product name that the BIOS reports, such as "Alienware m15 R7". The longest match wins. "#" stands for any four digits.</summary>
        public string Product;
        public Board Board;
        public int Keyboard;                  // its usual per-key keyboard, 0 = none or not documented
        public int RearId = 0x0550;           // product id of the case light controller (187C)
        public int[] Rear;                    // a RearRole for each light, null = not documented, so it is never touched
        public bool Tested, New;              // New = 2025 and later
        public bool Find;                     // nobody documented its lights, but the controller is known: the user finds them, one by one
        public bool Dell { get { return Id.StartsWith("dell"); } }

        public bool HasRear { get { return Find || Rear != null && Rear.Any(r => r >= RearRole.Halo && r <= RearRole.Head); } }
        /// <summary>The app can light its keyboard. Only these are offered in the selector.</summary>
        public bool Lights { get { return Keyboard != 0 || Zones; } }
        public bool Zones { get { return Board == Board.Zones && Rear != null; } }

        public string KeyText { get { return Keyboard != 0 ? "One light for each key" : Zones ? "Four zones" : Find ? "Turned on when a known keyboard is found" : "Not available yet"; } }
        public string RearText { get { bool halo = Rear != null && Rear.Any(r => r >= RearRole.Halo && r <= RearRole.HaloRight), head = Rear != null && Rear.Contains(RearRole.Head); return Rear == null && Find ? "Found with your help, one at a time" : Dell && halo ? "Light bar" : halo && head ? "Halo and alienhead" : halo ? "Halo" : head ? "Alienhead" : Dell ? "None" : "Not available yet"; } }
    }

    /// <summary>
    /// Light numbers: T-Troll/alien-tools, devices.csv, simoneanedda/alienware-rgb-studio for the 16 Area-51 and youmidianzi/ymcc for the 18 Area-51 (all MIT).
    /// The zone numbers of the G15 5511, 5520 and 5530 and of the G7 7500 are the ones OpenRGB documents.
    /// Fans: the Linux driver alienware-wmi-wmax lists the laptops that accept the same thermal commands, and the BIOS is asked before anything is written.
    /// </summary>
    public static class Models
    {
        const int No = RearRole.Nothing, Ring = RearRole.Halo, L = RearRole.HaloLeft, R = RearRole.HaloRight, Head = RearRole.Head, Power = RearRole.Power;
        const int K1 = RearRole.Zone1, K2 = RearRole.Zone2, K3 = RearRole.Zone3, K4 = RearRole.Zone4;

        static int[] Many(params int[] countAndRole) { var all = new List<int>(); for (int i = 0; i < countAndRole.Length; i += 2) all.AddRange(Enumerable.Repeat(countAndRole[i + 1], countAndRole[i])); return all.ToArray(); }

        public static readonly Model[] All =
        {
            new Model { Id = "18a51", Name = "18 Area-51", Product = "18 Area-51", New = true, Board = Board.NumPad, Keyboard = Boards.Area51Big, RearId = 0x0551, Rear = Many(31, Ring, 1, No, 1, Head, 2, Ring, 10, No) },
            new Model { Id = "16a51", Name = "16 Area-51", Product = "16 Area-51", New = true, Board = Board.Compact, Keyboard = Boards.Area51, RearId = 0x0551, Rear = Many(27, Ring, 1, Power, 1, Head, 1, R, 1, L, 10, No) },
            new Model { Id = "16xaurora", Name = "16X Aurora", Product = "16X Aurora", New = true, Find = true },
            new Model { Id = "16aurora", Name = "16 Aurora", Product = "16 Aurora", New = true, Find = true },
            new Model { Id = "m18r2", Name = "m18 R2", Product = "m18 R2", Board = Board.NumPad, Keyboard = 0xAAB1, RearId = 0x0551, Rear = new[] { Ring, Ring, Head, No, Power, Power } },
            new Model { Id = "m18r1", Name = "m18 R1", Product = "m18", Board = Board.NumPad, Keyboard = 0xBAB0, RearId = 0x0551, Rear = new[] { Ring, Ring, Head, No, Power } },
            new Model { Id = "x16", Name = "x16 R1, R2", Product = "x16" },
            new Model { Id = "m16r2", Name = "m16 R2", Product = "m16 R2", Board = Board.Compact, Keyboard = 0xD2B1, RearId = 0x0551, Rear = new[] { No, No, Head, No, Power } },
            new Model { Id = "m16r1", Name = "m16 R1", Product = "m16 R1", Board = Board.Compact, Keyboard = 0xD2B0, RearId = 0x0551, Rear = new[] { Ring, Ring, Head, No, Power } },
            new Model { Id = "x17r2", Name = "x17 R2", Product = "x17 R2", Board = Board.Compact, Keyboard = 0xCABC, Find = true },
            new Model { Id = "x17r1", Name = "x17 R1", Product = "x17", Board = Board.Compact, Keyboard = 0xCABC, Rear = Many(1, Power, 1, Head, 8, No, 10, Ring) },
            new Model { Id = "x15", Name = "x15 R1, R2", Product = "x15", Board = Board.Compact, Keyboard = 0xCABC, Find = true },
            new Model { Id = "x14", Name = "x14 R1, R2", Product = "x14", Find = true },
            new Model { Id = "m17r5", Name = "m17 R5", Product = "m17 R5", Board = Board.Compact, Keyboard = Boards.M15R7, Rear = new[] { L, R, Power, Head } },
            new Model { Id = "m17r4", Name = "m17 R4", Product = "m17 R4", Board = Board.NumPadMacro, Keyboard = 0x1A1C, Rear = new[] { Head, No, Power, Ring, Ring } },
            new Model { Id = "m17r3", Name = "m17 R3", Product = "m17 R3", Board = Board.NumPadMacro, Keyboard = 0x1A1C, Rear = new[] { Head, No, Power, Ring, Ring } },
            new Model { Id = "m17", Name = "m17 R1, R2", Product = "m17", Find = true },
            new Model { Id = "m15r7", Name = "m15 R7", Product = "m15 R7", Board = Board.Compact, Keyboard = Boards.M15R7, Rear = new[] { L, R, Power, Head, No }, Tested = true },
            new Model { Id = "m15r6", Name = "m15 R6", Product = "m15 R6", Board = Board.Zones, Rear = new[] { R, L, Power, Head, K1, K2, K3, K4 } },
            new Model { Id = "m15r5", Name = "m15 R5", Product = "m15 R5", Find = true },
            new Model { Id = "m15r4", Name = "m15 R4", Product = "m15 R4", Board = Board.Classic, Keyboard = 0x0A1C, Rear = new[] { Ring, Ring, Power, Head } },
            new Model { Id = "m15r3", Name = "m15 R3", Product = "m15 R3", Board = Board.Classic, Keyboard = 0x0A1C, Rear = new[] { Ring, Ring, Power, Head } },
            new Model { Id = "m15r2", Name = "m15 R2", Product = "m15 R2", Board = Board.Classic, Keyboard = 0x0A1C, Find = true },
            new Model { Id = "m15r1", Name = "m15 R1", Product = "m15", Board = Board.Zones, Rear = new[] { Head, Power, K1, K2, K3, K4 } },
            new Model { Id = "51mr2", Name = "Area-51m R2", Product = "Area-51m R2", Board = Board.NumPadMacro, Keyboard = 0x1A1C, Rear = new[] { Head, No, Power, Ring, Ring } },
            new Model { Id = "51mr1", Name = "Area-51m R1", Product = "Area-51m", Board = Board.NumPadMacro, Keyboard = 0x2A1C, Rear = new[] { Head, No, Power, Ring, Ring } },

            new Model { Id = "dellg16-7630", Name = "G16 7630", Product = "G16 7630", Board = Board.Compact, Keyboard = 0xCCBC },
            Zoned("G15", 5535, 0), Zoned("G15", 5530, 16), Zoned("G15", 5525, 0), Zoned("G15", 5521, 16, true), Zoned("G15", 5520, 16), Zoned("G15", 5515, 8), Zoned("G15", 5511, 0), Zoned("G15", 5510, 0),
            Zoned("G7", 7590, 0), Zoned("G7", 7500, 0, true), Zoned("G5", 5590, 0), Zoned("G5", 5505, 0), Zoned("G5", 5500, 0, true), Zoned("G3", 3590, 0),
            // Any other laptop of these families: the fans, and lights only if the user finds them
            new Model { Id = "dellg16", Name = "G16", Product = "G16 #", Find = true }, new Model { Id = "dellg15", Name = "G15", Product = "G15 #", Find = true },
            new Model { Id = "dellg5", Name = "G5", Product = "G5 #", Find = true }, new Model { Id = "dellg3", Name = "G3", Product = "G3 #", Find = true }
        };

        /// <summary>A Dell G with a keyboard of four zones, numbered in a row from "first". The light bar, where there is one, always has numbers 4 to 15.</summary>
        static Model Zoned(string family, int number, int first, bool bar = false)
        {
            var rear = new int[Math.Max(first + 4, bar ? 16 : 0)]; for (int i = 0; i < 4; i++) rear[first + i] = K1 + i;
            if (bar) for (int i = 4; i < 16; i++) rear[i] = Ring;
            return new Model { Id = "dell" + family.ToLowerInvariant() + "-" + number, Name = family + " " + number, Product = family + " " + number, Board = Board.Zones, Rear = rear };
        }

        /// <summary>Another laptop: the app shows readings and changes nothing in the fans.</summary>
        public static readonly Model Unknown = new Model { Id = "", Name = "Other Laptop", Product = "\n" };

        public static string Product() { return Bios("SystemProductName"); }
        static string Bios(string value) { return Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", value, null) as string ?? ""; }

        /// <summary>
        /// The laptop with this product name. A revision that is not in the table is known by its name and keeps the fans,
        /// but its lights are not taken for those of another revision.
        /// </summary>
        public static Model Detect(string product)
        {
            bool dell = Regex.IsMatch(product, @"^(Dell\s+)?G(3|5|7|15|16)\s", RegexOptions.IgnoreCase);
            if (!dell && product.IndexOf("Alienware", StringComparison.OrdinalIgnoreCase) < 0 || Regex.IsMatch(product, @"\bG5\s+(5000|5090)\b", RegexOptions.IgnoreCase)) return Unknown; // those two are desktops
            string p = Regex.Replace(Regex.Replace(product, @"Alienware|\bDell\b|\bAMD\b|\bRyzen\b|\bSpecial\b|\bSE\b|\bEd(ition|\.|\b)", " ", RegexOptions.IgnoreCase), @"\s+", " ").Trim();
            var best = All.Where(m => m.Dell == dell && Regex.IsMatch(p, "(^|\\s)" + Pattern(m) + "($|\\s)", RegexOptions.IgnoreCase)).OrderByDescending(m => m.Product.Replace("#", "").Length).FirstOrDefault();
            if (best == null) return Unknown;
            if (best.Product.EndsWith("#")) return new Model { Id = best.Id, Name = p, Product = best.Product, Find = true };
            string rest = Regex.Replace(p, Pattern(best), "", RegexOptions.IgnoreCase).Trim();
            if (Regex.IsMatch(rest, "^R\\d", RegexOptions.IgnoreCase) && best.Name.IndexOf(rest.Substring(0, 2), StringComparison.OrdinalIgnoreCase) < 0)
                return new Model { Id = "", Name = p, Product = best.Product, New = best.New, Find = true };
            return best;
        }
        static string Pattern(Model m) { return Regex.Escape(m.Product).Replace("\\#", "\\d{4}"); }

        public static Model Find(string id) { return All.FirstOrDefault(m => m.Id == id); }

        /// <summary>Lights of the chosen model go to this computer only if the computer itself is not documented. Otherwise it is only a preview.</summary>
        public static bool Preview(Model real, Model chosen) { return chosen != real && (real.Keyboard != 0 || real.Rear != null); }

        // ---------- the parts of this computer ----------

        public static string Cpu() { return ShortCpu(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) as string ?? ""); }

        public static string ShortCpu(string s)
        {
            s = Regex.Replace(s, @"\(R\)|\(TM\)|\d+th Gen|\bIntel\b|\bAMD\b|\bCPU\b|\bProcessor\b|@.*$|\d+-Core|with Radeon.*$|w/.*$", " ", RegexOptions.IgnoreCase);
            return Regex.Replace(s, @"\s+", " ").Trim();
        }

        /// <summary>The highest value for the CPU limit in MHz: the usual clock, which is the most the processor promises to hold.</summary>
        public static int CpuTop(Model real)
        {
            if (real.Tested) return 2300;
            object v = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", null);
            return v is int ? Math.Max(1200, Math.Min(4000, (int)v / 100 * 100)) : 2300;
        }

        public static string Gpu()
        {
            var names = new List<string>();
            using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                if (k != null) foreach (string n in k.GetSubKeyNames().Where(x => Regex.IsMatch(x, @"^\d{4}$")))
                    try { using (var g = k.OpenSubKey(n)) { string d = g == null ? null : g.GetValue("DriverDesc") as string; if (d != null) names.Add(d); } } catch (System.Security.SecurityException) { }
            return ShortGpu(names.FirstOrDefault(n => n.Contains("NVIDIA")) ?? names.FirstOrDefault(n => n.Contains("Radeon RX")) ?? names.FirstOrDefault() ?? "");
        }

        public static string ShortGpu(string s) { return Regex.Replace(Regex.Replace(s, @"NVIDIA|GeForce|Laptop GPU|\bAMD\b|\(R\)|\(TM\)|\bIntel\b", " "), @"\s+", " ").Trim(); }
    }
}
