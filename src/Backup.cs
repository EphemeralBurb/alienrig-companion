using System;
using System.IO;
using System.Runtime.Serialization.Json;

namespace M15Control
{
    /// <summary>A copy of the settings in one file: fans, lights, profiles, limits, shortcuts and the rest. What Optimize changed in Windows is not in it.</summary>
    public class Backup
    {
        const string Mark = "AlienRig Companion settings";
        public string Kind { get; set; } public string Version { get; set; } public string When { get; set; } public Settings Settings { get; set; }

        public static string FileName { get { return "AlienRig Settings " + DateTime.Now.ToString("yyyy-MM-dd") + ".json"; } }
        /// <summary>The settings from before the last restore.</summary>
        public static string Before { get { return Path.Combine(Settings.Folder, "settings-before-restore.json"); } }

        static T Copy<T>(T value) { using (var m = new MemoryStream()) { var j = new DataContractJsonSerializer(typeof(T)); j.WriteObject(m, value); m.Position = 0; return (T)j.ReadObject(m); } }

        /// <summary>Changes that are only for now, such as the lights of an open program, are taken out first.</summary>
        static Settings Clean(Settings s)
        {
            var c = Copy(s); if (c.FanBefore != null) { if (c.FanMode == "") c.FanMode = c.FanBefore; c.FanBefore = null; }
            c.ChargeWas = null; c.Mini.On = s.Mini.On; return Settings.Fix(c, true);
        }

        public static void Save(string file, Settings s, string version) { Settings.Write(file, new Backup { Kind = Mark, Version = version, When = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), Settings = Clean(s) }); }

        /// <summary>HardwareException if it is not a backup of this app.</summary>
        public static Backup Open(string file)
        {
            Backup b = null; try { if (new FileInfo(file).Length < 5 << 20) b = Settings.Read<Backup>(file); } catch (IOException) { } catch (Exception e) { if (!(e is FormatException) && !(e is System.Xml.XmlException) && !(e is InvalidCastException) && !(e is ArgumentException)) throw; }
            if (b == null || b.Kind != Mark || b.Settings == null) throw new HardwareException("That file is not a backup of " + AppInfo.Name + ", or it is damaged. Nothing was changed.");
            Settings.Fix(b.Settings, true); return b;
        }

        /// <summary>What belongs to this laptop stays: what the BIOS had before the charge limit.</summary>
        public static Settings Merge(Settings now, Settings back) { back.ChargeWas = now.ChargeWas; back.FanBefore = now.FanBefore; return back; }
    }
}
