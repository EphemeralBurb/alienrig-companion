using System;
using System.Collections.Generic;
using System.Linq;

namespace M15Control
{
    /// <summary>The profiles that come with the app, and the one that starts as the user's own. All of them can be changed and given back their first setup. They are switched on by hand, with a key, or by an open program.</summary>
    public static class Ready
    {
        public const string Turbo = "turbo", Mine = "mine";
        public const string LiveNone = "none", LiveHeat = "heat", LiveCharge = "charge", LiveBoth = "both";

        public static readonly AppProfile[] All =
        {
            Make(Turbo, "Turbo", "Fans at 100% and no limits", "max", BoostMode.Full, -1, "", ""),
            Make("games", "Games", "Early fans, 55 W for cooler graphics", "gaming", BoostMode.Full, 55, "", ""),
            Make("battery", "Long Battery", "15 W, charge on the top row, rear lights off", "silent", BoostMode.Off, 15, LiveCharge, "", RearLight.Off),
            Make("browse", "Classes and Browsing", "Silent fans, 3 GHz and 25 W", "silent", BoostMode.Cooler, 25, "", ""),
            Make("night", "Quiet Night", "Silent fans, 20 W and all lights off", "silent", BoostMode.Off, 20, LiveNone, "off", RearLight.Off),
        };

        static AppProfile Make(string id, string name, string hint, string fan, string boost, int watts, string live, string light, string rear = "") { return new AppProfile { Id = id, Name = name, Hint = hint, Fan = fan, Boost = boost, Watts = watts, Live = live, Light = light, Halo = rear, Head = rear, Exe = "", File_ = "", Use = "" }; }

        /// <summary>Where My Profile starts.</summary>
        public static AppProfile Start() { return Make(Mine, "My Profile", null, "daily", "mhz:3500", 45, LiveBoth, ""); }

        /// <summary>Came with 0.4.0, and was removed. The programs that used it keep what it did.</summary>
        public const string Gone = "render";
        public static void Keep(AppProfile p) { if (p.Use != Gone) return; p.Use = ""; p.Fan = "max"; p.Boost = BoostMode.Cooler; p.Watts = 65; p.Live = LiveHeat; p.Light = p.Halo = p.Head = ""; }

        static AppProfile First(string id) { return id == Mine ? Start() : All.FirstOrDefault(p => p.Id == id); }
        static bool Same(AppProfile a, AppProfile b) { return a.Name == b.Name && a.Fan == b.Fan && a.Boost == b.Boost && a.Watts == b.Watts && a.Live == b.Live && a.Light == b.Light && a.Halo == b.Halo && a.Head == b.Head; }
        public static bool Changed(AppProfile p) { var f = First(p.Id); return f != null && !Same(p, f); }

        /// <summary>Made by the user. There can be a few of them, so the list stays short.</summary>
        public const string Own = "own"; public const int Most = 6;
        public static bool IsOwn(string id) { return id != null && id.StartsWith(Own); }

        /// <summary>A new profile that does what "like" does, and is in the list from now on. Null when there are enough.</summary>
        public static AppProfile Add(Settings s, string name, AppProfile like)
        {
            if (s.Made.Count >= Most) return null; int n = 1; while (s.Made.Any(x => x.Id == Own + n)) n++; string called = name; for (int i = 2; Every(s).Any(x => string.Equals(x.Name, called, StringComparison.OrdinalIgnoreCase)); i++) called = name + " " + i;
            var p = Make(Own + n, called, null, "", "", 0, "", "").Take(like); p.Clean(); s.Made.Add(p); s.Shortcuts = Shortcut.Fix(s.Shortcuts, s.Made); return p;
        }

        /// <summary>The programs that used it keep what it did.</summary>
        public static void Delete(Settings s, string id)
        {
            var p = s.Made.FirstOrDefault(x => x.Id == id); if (p == null) return; s.Made.Remove(p); if (s.Using == id) s.Using = "";
            foreach (var x in s.Profiles.Where(x => x.Use == id)) { x.Take(p); x.Use = ""; } s.Shortcuts = Shortcut.Fix(s.Shortcuts, s.Made);
        }

        public static List<AppProfile> FixOwn(List<AppProfile> saved)
        {
            var good = new List<AppProfile>(); if (saved == null) return good;
            foreach (var p in saved.Where(x => x != null && IsOwn(x.Id) && x.Id.Length < 8)) { if (good.Count >= Most || good.Any(x => x.Id == p.Id)) continue; p.Use = p.Exe = ""; p.Name = string.IsNullOrWhiteSpace(p.Name) ? "Profile" : p.Name; p.Clean(); good.Add(p); }
            return good;
        }

        /// <summary>One to change. It counts from Store on.</summary>
        public static AppProfile Open(Settings s, string id) { var p = Find(s, id); return p == null || !All.Contains(p) ? p : Make(p.Id, p.Name, null, p.Fan, p.Boost, p.Watts, p.Live, p.Light).Take(p); }
        public static void Store(Settings s, AppProfile p) { if (p.Id == Mine) { s.Mine = p; return; } if (IsOwn(p.Id)) return; s.Edited.RemoveAll(x => x.Id == p.Id); if (Changed(p)) s.Edited.Add(p); }
        public static void Reset(Settings s, string id) { if (id == Mine) s.Mine = Start(); else s.Edited.RemoveAll(x => x.Id == id); }

        /// <summary>Saved changes are never trusted blindly.</summary>
        public static List<AppProfile> Fix(List<AppProfile> saved)
        {
            var good = new List<AppProfile>(); if (saved == null) return good;
            foreach (var d in All) { var p = saved.FirstOrDefault(x => x != null && x.Id == d.Id); if (p == null) continue; p.Use = p.Exe = ""; p.Name = string.IsNullOrWhiteSpace(p.Name) ? d.Name : p.Name; p.Halo = p.Halo ?? d.Halo; p.Head = p.Head ?? d.Head; /* saved before 0.5.0, without these */ p.Clean(); if (Changed(p)) good.Add(p); }
            return good;
        }

        public static IEnumerable<AppProfile> Every(Settings s) { return All.Select(d => s.Edited.FirstOrDefault(p => p.Id == d.Id) ?? d).Concat(new[] { s.Mine }).Concat(s.Made); }
        public static AppProfile Find(Settings s, string id) { return string.IsNullOrEmpty(id) ? null : Every(s).FirstOrDefault(p => p.Id == id); }

        /// <summary>What a profile really changes: a program can point to one of the profiles above.</summary>
        public static AppProfile Does(Settings s, AppProfile p) { return p == null ? null : Find(s, p.Use) ?? p; }

        /// <summary>After this one comes the next, and after the last one, automatic again.</summary>
        public static string Next(Settings s) { var all = Every(s).Select(p => p.Id).ToList(); int i = all.IndexOf(s.Using); return i + 1 < all.Count ? all[i + 1] : ""; }

        public static string Describe(AppProfile p, Func<string, string> fan, Func<string, string> light)
        {
            if (p.Hint != null) return p.Hint; var t = new List<string>();
            if (p.Fan != "") t.Add(fan(p.Fan) + " fans"); if (p.Boost != "") t.Add(p.Boost == BoostMode.Full ? "full speed" : p.Boost == BoostMode.Off ? "no boost" : p.Boost == BoostMode.Custom ? "your clocks" : p.Boost == BoostMode.Cooler ? "3 GHz" : BoostMode.Ghz(BoostMode.Mhz(p.Boost))); if (p.Watts != 0) t.Add(p.Watts < 0 ? "no watt limit" : p.Watts + " W"); if (p.Light != "") t.Add(p.Light == "off" ? "dark keys" : light(p.Light) + " keys"); if (p.Halo == RearLight.Off && p.Head == RearLight.Off) t.Add("rear lights off"); else if (p.Halo != "" || p.Head != "") t.Add("own " + (p.Head == "" ? "halo" : p.Halo == "" ? "alienhead" : "rear lights"));
            if (p.Live == LiveNone && t.Count == 0) t.Add("no live info"); else if (p.Live != "" && p.Live != LiveNone && t.Count < 4) t.Add(p.Live == LiveHeat ? "temperature on the keys" : p.Live == LiveCharge ? "charge on the keys" : "live keys");
            string all = string.Join(", ", t); return all == "" ? "Changes nothing yet" : char.ToUpper(all[0]) + all.Substring(1);
        }

        public static readonly string[][] Watts = new[] { new[] { "0", "No Change" }, new[] { "-1", "No Limit" } }.Concat(new[] { 15, 20, 25, 35, 45, 55, 65, 80, 95 }.Select(w => new[] { w.ToString(), w + " W" })).ToArray();
        public static readonly string[][] Live = { new[] { "", "No Change" }, new[] { LiveNone, "None" }, new[] { LiveHeat, "Temperature" }, new[] { LiveCharge, "Battery" }, new[] { LiveBoth, "Both" } };
        public static readonly string[][] Boosts = new[] { new[] { "", "No Change" }, new[] { BoostMode.Full, "Full" } }.Concat(new[] { 4000, 3500 }.Select(m => new[] { "mhz:" + m, BoostMode.Name("mhz:" + m) })).Concat(new[] { new[] { BoostMode.Cooler, "Up to 3.0 GHz" }, new[] { "mhz:2500", "Up to 2.5 GHz" }, new[] { "mhz:2000", "Up to 2.0 GHz" }, new[] { BoostMode.Off, "Off" }, new[] { BoostMode.Custom, "Custom, From Power" } }).ToArray();
    }
}
