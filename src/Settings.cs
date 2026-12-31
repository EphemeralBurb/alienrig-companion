using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using Microsoft.Win32;

namespace M15Control
{
    public class FanPreset
    {
        public string Id, Name, Hint;
        public CurvePoint[] Cpu, Gpu;
    }

    /// <summary>Shaped on an m15 R7 with i7-12700H and RTX 3070 Ti, where 100% is about 5200 RPM. They follow the temperature, so they also suit other models.</summary>
    public static class Presets
    {
        public const string Custom = "custom";

        public static readonly FanPreset[] Fans =
        {
            new FanPreset { Id = "silent", Name = "Silent", Hint = "For classes, video and browsing. The same as Dell's Quiet mode until about 72 °C, then it speeds up.",
                Cpu = C(50,0, 74,0, 80,30, 86,65, 92,100), Gpu = C(50,0, 72,0, 76,35, 80,70, 83,100) }, // this laptop rests at 65 to 70, so 0% must reach past that
            new FanPreset { Id = "daily", Name = "Daily", Hint = "For everyday use. Moderate noise and lower temperatures.",
                Cpu = C(45,0, 60,20, 72,45, 82,75, 90,100), Gpu = C(45,0, 58,20, 67,45, 75,75, 82,100) },
            new FanPreset { Id = "gaming", Name = "Gaming", Hint = "Gets ahead of the heat in long sessions.",
                Cpu = C(40,20, 55,40, 68,65, 78,88, 85,100), Gpu = C(40,25, 55,50, 65,70, 73,90, 78,100) },
            new FanPreset { Id = "max", Name = "Max", Hint = "Fans always at 100%. For renders and stress tests.",
                Cpu = C(30,100, 100,100), Gpu = C(30,100, 100,100) }
        };

        /// <summary>Where Custom starts: between Silent and Daily, so it is not loud before the user shapes it.</summary>
        public static readonly CurvePoint[] StartCpu = C(45,0, 60,15, 72,35, 83,55, 90,80, 95,100), StartGpu = C(45,0, 60,20, 70,40, 78,60, 82,85, 85,100);

        public static string ProfileHint(byte id)
        {
            string s = "The BIOS controls the fan speed. Fan curves are not used in this mode.";
            switch (id)
            {
                case 0xA4: return "Dell's strongest mode. It is meant to allow more power, so it can run hotter. " + s;
                case 0xA5: return "A little quieter than Balanced. " + s;
                case 0xA3: return "Dell's quietest mode, so it can run hotter. " + s;
                default: return s;
            }
        }

        static CurvePoint[] C(params int[] v)
        {
            var p = new CurvePoint[v.Length / 2];
            for (int i = 0; i < p.Length; i++) p[i] = new CurvePoint(v[i * 2], v[i * 2 + 1]);
            return p;
        }

        public static string ProfileName(byte id)
        {
            switch (id)
            {
                case 0x00: return "Manual";
                case 0xA0: return "Balanced";
                case 0xA1: return "Balanced Plus";
                case 0xA2: return "Cool";
                case 0xA3: return "Quiet";
                case 0xA4: return "Performance";
                case 0xA5: return "Low Power";
                case 0x96: return "Quiet";
                case 0x97: return "Balanced";
                case 0x98: return "Balanced Plus";
                case 0x99: return "Performance";
                default: return "Mode 0x" + id.ToString("X");
            }
        }
    }

    public class Settings
    {
        public string FanMode { get; set; }     // "", a preset id, "custom", or "bios:A4"
        public List<CurvePoint> CustomCpu { get; set; }
        public List<CurvePoint> CustomGpu { get; set; }
        public bool ManualFans { get; set; }    // the user accepted Dell's manual mode, with its turbo light
        public string LightMode { get; set; }   // "" until the user picks something; "off", "custom" or an effect id
        public List<LightParams> Lights { get; set; }
        public int[] CustomColors { get; set; } // by light number
        public int Brightness { get; set; }

        public string Model { get; set; }       // the laptop picked by hand, null = the one that was detected
        public int TryKeyboard { get; set; }    // an undocumented keyboard that the user agreed to try
        public int[] TopRpm { get; set; }       // measured top speed of the CPU and GPU fan
        public string TopFor { get; set; }      // on which computer

        // Halo and alienhead
        public int[] RearZones { get; set; }    // a RearRole for each light, null until the user has found them
        public bool RearGuessed { get; set; }   // the known numbers of this model were filled in once
        public int RearMethod { get; set; }     // which way of talking to the controller worked
        public bool RearOn { get; set; }
        public bool RearSave { get; set; }      // off on battery
        public RearLight Halo { get; set; }
        public RearLight Head { get; set; }
        public int RearLevel { get; set; }      // brightness, lowered only by the schedule

        public Schedule NightKeys { get; set; }
        public Schedule NightRear { get; set; }

        // On battery
        public bool Hz60 { get; set; }
        public bool Saver { get; set; }
        public bool DimKeys { get; set; }
        public bool LowAuto { get; set; }       // Low Power when unplugged
        public bool LowNow { get; set; }        // Low Power until it is switched off
        public int CpuMax { get; set; }         // MHz
        public int GpuMax { get; set; }
        public string Boost { get; set; }       // a BoostMode, plugged in or not
        public int BoostP { get; set; }         // MHz for Custom: the fast cores
        public int BoostE { get; set; }         // and the efficient ones
        public bool HoldOn { get; set; }        // stay under some watts
        public int HoldWatts { get; set; }
        public int ChargeStop { get; set; }     // percent, only used when the charge limit is switched on
        public ChargeSetting ChargeWas { get; set; } // what the BIOS had before the app changed it, null = not changed

        // Readings on the lights
        public int HeatKeys { get; set; }       // 0 = no, 1 = the row of numbers, 2 = every key
        public bool ChargeKeys { get; set; }    // the top row

        public MiniOptions Mini { get; set; }
        public string Sound { get; set; }       // how loud the clicks of the window are, one of Sounds.All
        public bool TourSeen { get; set; }      // the tutorial opens by itself only once
        public List<Shortcut> Shortcuts { get; set; } // null = the ones it comes with
        public AppProfile Mine { get; set; }    // the profile that the user shapes
        public List<AppProfile> Edited { get; set; } // the ready-made ones that the user changed
        public bool LongAuto { get; set; }      // the Long Battery profile when unplugged
        public List<AppProfile> Made { get; set; } // profiles that the user added
        public string Using { get; set; }       // the profile switched on by hand, "" = automatic
        public bool ProfilesOn { get; set; }
        public List<AppProfile> Profiles { get; set; }
        public string LightBefore { get; set; } // keyboard style to go back to when the app of a profile closes, null = no profile changed it
        public string FanBefore { get; set; }   // fan mode to go back to when the charger returns

        public Settings() { RearOn = RearSave = true; Halo = new RearLight(); Head = new RearLight(); RearLevel = 100; NightKeys = new Schedule(); NightRear = new Schedule(); Brightness = 100; Hz60 = Saver = DimKeys = LowAuto = true; CpuMax = 1800; GpuMax = 900; FanMode = LightMode = ""; Boost = BoostMode.Full; BoostP = BoostMode.StartP; BoostE = BoostMode.StartE; HoldWatts = 45; ChargeStop = 80; Mini = new MiniOptions(); Mine = Ready.Start(); Edited = new List<AppProfile>(); Made = new List<AppProfile>(); Using = ""; ProfilesOn = true; Profiles = new List<AppProfile>(); }

        // Still the first name of the app, so nobody loses their settings.
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "m15 Control");
        public static string File_ { get { return Path.Combine(Folder, "settings.json"); } }
        public static string BatteryFile { get { return Path.Combine(Folder, "battery.json"); } }

        const int MaxFile = 4 << 20;
        public static T Read<T>(string path) where T : class
        {
            try
            {
                // Settings and backups can come from anywhere: only small files, and not endlessly nested ones, which would crash the reader.
                var limits = new System.Xml.XmlDictionaryReaderQuotas { MaxDepth = 32, MaxArrayLength = 1 << 20, MaxStringContentLength = 1 << 16, MaxNameTableCharCount = 1 << 20, MaxBytesPerRead = 1 << 16 };
                if (File.Exists(path) && new FileInfo(path).Length <= MaxFile) using (var f = File.OpenRead(path)) using (var r = JsonReaderWriterFactory.CreateJsonReader(f, limits)) return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(r);
            }
            catch (Exception) { } // whatever is wrong with the file, it only means that nothing was saved
            return null;
        }

        public static void Write<T>(string path, T value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            using (var f = File.Create(tmp)) new DataContractJsonSerializer(typeof(T)).WriteObject(f, value);
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }

        public static Settings Load(bool demo)
        {
            return Fix((demo ? null : Read<Settings>(File_)) ?? new Settings(), demo);
        }

        /// <summary>Saved settings, or the ones of a backup, are never trusted blindly.</summary>
        public static Settings Fix(Settings s, bool demo)
        {
            if (s.CustomCpu == null || s.CustomGpu == null || s.CustomCpu.Count < 2 || s.CustomGpu.Count < 2)
            {
                s.CustomCpu = Presets.StartCpu.ToList(); s.CustomGpu = Presets.StartGpu.ToList();
            }
            if (!demo) StartOver(s, FromAlienfan("Fan-0-257"), FromAlienfan("Fan-1-262"));
            s.CustomCpu = Curve.Clean(s.CustomCpu); s.CustomGpu = Curve.Clean(s.CustomGpu);
            if (s.CustomColors == null || s.CustomColors.Length != 256) s.CustomColors = Enumerable.Repeat(0xFFFFFF, 256).ToArray();
            var saved = s.Lights ?? new List<LightParams>();
            s.Lights = Effects.All.Select(p => Effects.Clean(p, saved.FirstOrDefault(x => x != null && x.Id == p.Id))).ToList();
            s.CpuMax = Math.Max(800, Math.Min(4000, s.CpuMax)); s.GpuMax = Math.Max(300, Math.Min(1500, s.GpuMax));
            // Settings saved by an older version do not have these.
            s.BoostP = s.BoostP == 0 ? BoostMode.StartP : Math.Max(BoostMode.Low, Math.Min(6000, s.BoostP)); s.BoostE = s.BoostE == 0 ? BoostMode.StartE : Math.Max(BoostMode.Low, Math.Min(6000, s.BoostE));
            s.HoldWatts = s.HoldWatts == 0 ? 45 : Math.Max(10, Math.Min(150, s.HoldWatts)); s.ChargeStop = s.ChargeStop == 0 ? 80 : Math.Max(55, Math.Min(100, s.ChargeStop)); s.HeatKeys = Math.Max(0, Math.Min(2, s.HeatKeys));
            s.Mini = s.Mini ?? new MiniOptions(); s.Mini.Fix(); s.Made = Ready.FixOwn(s.Made); s.Shortcuts = Shortcut.Fix(s.Shortcuts, s.Made);
            s.Brightness = Math.Max(0, Math.Min(100, s.Brightness)); if (s.Sound == null || !Sounds.All.Any(x => x[0] == s.Sound)) s.Sound = Sounds.Faint;
            s.Halo = s.Halo ?? new RearLight(); s.Head = s.Head ?? new RearLight();
            if (s.RearZones != null && !s.RearZones.Any(x => x >= RearRole.Halo && x <= RearRole.Head || RearRole.IsZone(x))) s.RearZones = null; // nothing was found last time
            s.NightKeys = s.NightKeys ?? new Schedule(); s.NightRear = s.NightRear ?? new Schedule();
            if (s.NightKeys.StyleId != Presets.Custom && Effects.Find(s.NightKeys.StyleId) == null) s.NightKeys.StyleId = "breathing";
            s.NightRear.StyleId = s.NightRear.StyleId ?? RearLight.Color_;
            if (!BoostMode.All.Contains(s.Boost)) s.Boost = BoostMode.Full;
            s.Mine = s.Mine ?? Ready.Start(); s.Mine.Id = Ready.Mine; s.Mine.Use = s.Mine.Exe = ""; s.Mine.Name = string.IsNullOrWhiteSpace(s.Mine.Name) ? "My Profile" : s.Mine.Name; s.Mine.Clean(); s.Edited = Ready.Fix(s.Edited);
            if (Ready.Find(s, s.Using) == null) s.Using = "";
            s.Profiles = (s.Profiles ?? new List<AppProfile>()).Where(p => p != null && !string.IsNullOrEmpty(p.Exe)).ToList();
            foreach (var p in s.Profiles) { p.Id = null; Ready.Keep(p); p.Clean(); if (Ready.Find(s, p.Use) == null) p.Use = ""; }
            if (s.LightBefore != null) { if (s.NightKeys.Before != null) s.NightKeys.Before.LightMode = s.LightBefore; else s.LightMode = s.LightBefore; s.LightBefore = null; } // the app closed in the middle of a profile
            s.FanMode = s.FanMode ?? ""; s.LightMode = s.LightMode ?? "";
            return s;
        }

        /// <summary>
        /// Custom used to be a copy of the alienfan curve, which asks for 100% from 80 degrees (CPU) and 75 (GPU), so it was always at full speed.
        /// If nobody edited that copy, it is replaced.
        /// </summary>
        public static void StartOver(Settings s, List<CurvePoint> cpu, List<CurvePoint> gpu)
        {
            Func<List<CurvePoint>, List<CurvePoint>, bool> same = (a, b) => b != null && a.Count == b.Count && a.Zip(b, (x, y) => x.T == y.T && x.B == y.B).All(x => x);
            if (same(s.CustomCpu, cpu) && same(s.CustomGpu, gpu)) { s.CustomCpu = Presets.StartCpu.ToList(); s.CustomGpu = Presets.StartGpu.ToList(); }
        }

        public LightParams Light(string id) { return Lights.First(x => x.Id == id); }

        public void Save() { Write(File_, this); }

        /// <summary>Reads the curve already set in alienfan-gui: pairs of temperature and boost bytes.</summary>
        static List<CurvePoint> FromAlienfan(string value)
        {
            using (var k = Registry.CurrentUser.OpenSubKey("SOFTWARE\\Alienfan\\Sensors"))
            {
                var b = k == null ? null : k.GetValue(value) as byte[];
                return b == null ? null : ParseAlienfan(b);
            }
        }

        public static List<CurvePoint> ParseAlienfan(byte[] b)
        {
            var list = new List<CurvePoint>();
            for (int i = 0; i + 1 < b.Length; i += 2) list.Add(new CurvePoint(b[i], b[i + 1]));
            list = Curve.Clean(list);
            return list.Count < 2 ? null : list;
        }
    }
}
