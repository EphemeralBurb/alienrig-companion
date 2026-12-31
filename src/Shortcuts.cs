using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace M15Control
{
    /// <summary>
    /// One action and its keys. "3:119" = Ctrl and Alt (the numbers Windows uses) with the key 119. "raw:255:18:2" and "hid:02-51-00" = keys made for the laptop, by what they send. "" = none.
    /// </summary>
    public class Shortcut
    {
        public const string Next = "next", Fan = "fan", Theme_ = "theme", Low = "low", Mini = "mini", Profile = "profile:";
        public string Action { get; set; }
        public string Keys { get; set; }

        /// <summary>Alt+Ctrl with an F key: free in most programs, and it types nothing in any language, unlike Ctrl+Alt with a letter.</summary>
        static readonly string[][] Start =
        {
            new[] { Profile + Ready.Turbo, "0:128" }, new[] { Profile + "games", "hid:02-51-00" }, new[] { Profile + "battery", "hid:02-52-00" }, new[] { Profile + "browse", "hid:02-53-00" }, new[] { Profile + "night", "hid:02-54-00" }, new[] { Profile + Ready.Mine, "hid:02-55-00" },
            new[] { Next, "3:119" }, new[] { Fan, "3:120" }, new[] { Theme_, "3:121" }, new[] { Low, "3:122" }, new[] { Mini, "3:123" },
        };

        /// <summary>"made" are the profiles of the user, which start without keys.</summary>
        public static List<Shortcut> Fix(List<Shortcut> s, List<AppProfile> made = null)
        {
            var known = (s ?? new List<Shortcut>()).Where(x => x != null && x.Action != null).ToList(); var gone = known.FirstOrDefault(x => x.Action == Profile + Ready.Gone);
            if (gone != null) { known.Remove(gone); var heir = known.FirstOrDefault(x => x.Action == Profile + "battery"); if (heir == null) gone.Action = Profile + "battery"; if (heir == null) known.Add(gone); else if (string.IsNullOrEmpty(heir.Keys)) heir.Keys = gone.Keys; } // Rendering left its key to Long Battery
            var taken = new HashSet<string>(known.Where(x => x.Keys != null && Good(x.Keys)).Select(x => x.Keys));
            var all = Start.ToList(); if (made != null) all.InsertRange(all.FindIndex(d => d[0] == Next), made.Select(p => new[] { Profile + p.Id, "" }));
            return all.Select(d => { var had = known.FirstOrDefault(x => x.Action == d[0]); return new Shortcut { Action = d[0], Keys = had == null ? taken.Contains(d[1]) ? "" : d[1] : had.Keys != null && Good(had.Keys) ? had.Keys : "" }; }).ToList();
        }

        public static string Name(string action, Settings s)
        {
            if (action.StartsWith(Profile)) { var p = Ready.Find(s, action.Substring(Profile.Length)); return p == null ? "" : p.Name; }
            return action == Next ? "Next Profile" : action == Fan ? "Next Fan Mode" : action == Theme_ ? "Next Theme" : action == Low ? "Low Power" : "Mini Monitor";
        }

        /// <summary>It stops working in every other program, so not a key that types or that they use a lot, such as Ctrl+C or Alt+F4. An F key needs one of Ctrl, Alt and Windows; the others need two. Ctrl+Alt with a letter is AltGr, which types @ and more.</summary>
        public static bool Good(string keys)
        {
            if (keys == "") return true; int part; if (keys.StartsWith("raw:")) { var r = keys.Split(':'); return r.Length == 4 && int.TryParse(r[2], out part); } if (keys.StartsWith("hid:")) return keys.Length > 6 && keys.Length < 20;
            int m, k; if (!Parse(keys, out m, out k)) return false; if (k >= 0x7C && k <= 0x87) return true; if (k >= 0x70 && k <= 0x7B) return (m & 11) != 0 && !(m == 1 && k == 0x73);
            int held = (m & 1) + (m >> 1 & 1) + (m >> 2 & 1) + (m >> 3 & 1); bool types = k >= 0x30 && k <= 0x5A || k >= 0xBA && k <= 0xE2; return held > 1 && (m & 11) != 0 && !(types && m == 3);
        }

        public static bool Parse(string keys, out int mods, out int vk) { mods = vk = 0; var p = (keys ?? "").Split(':'); return p.Length == 2 && int.TryParse(p[0], out mods) && int.TryParse(p[1], out vk) && mods >= 0 && mods < 16 && vk > 0 && vk < 255; }

        /// <summary>What the keys made for the laptop send, by the name printed on them.</summary>
        static readonly Dictionary<string, string> Laptop = new Dictionary<string, string> { { "0:128", "Fn + F1" }, { "0:129", "Fn + F7" }, { "hid:02-51-00", "Fn + F2" }, { "hid:02-52-00", "Fn + F3" }, { "hid:02-53-00", "Fn + F4" }, { "hid:02-54-00", "Fn + F5" }, { "hid:02-55-00", "Fn + F6" } }; // as read on an m15 R7

        public static string Show(string keys)
        {
            string name; if (string.IsNullOrEmpty(keys)) return "None"; if (Laptop.TryGetValue(keys, out name)) return name;
            if (keys.StartsWith("raw:")) { var p = keys.Split(':'); return "Laptop Key " + int.Parse(p[2], CultureInfo.InvariantCulture).ToString("X2"); }
            if (keys.StartsWith("hid:")) return "Special Key " + keys.Substring(4);
            int m, k; if (!Parse(keys, out m, out k)) return "None"; var t = new List<string>(); if ((m & 2) != 0) t.Add("Ctrl"); if ((m & 1) != 0) t.Add("Alt"); if ((m & 4) != 0) t.Add("Shift"); if ((m & 8) != 0) t.Add("Win");
            string key = KeyInterop.KeyFromVirtualKey(k).ToString(); if (key.Length == 2 && key[0] == 'D' && char.IsDigit(key[1])) key = key.Substring(1); if (key.StartsWith("NumPad")) key = "Num " + key.Substring(6); t.Add(key); return string.Join(" + ", t);
        }

        /// <summary>From the keys that are down, or null while only Ctrl, Alt and the like are.</summary>
        public static string From(KeyEventArgs e)
        {
            var k = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key; int vk = KeyInterop.VirtualKeyFromKey(k); if (vk == 0 || vk >= 0x10 && vk <= 0x12 || vk == 0x5B || vk == 0x5C || vk >= 0xA0 && vk <= 0xA5) return null;
            var m = Keyboard.Modifiers; return ((m.HasFlag(ModifierKeys.Alt) ? 1 : 0) | (m.HasFlag(ModifierKeys.Control) ? 2 : 0) | (m.HasFlag(ModifierKeys.Shift) ? 4 : 0) | (m.HasFlag(ModifierKeys.Windows) ? 8 : 0)) + ":" + vk;
        }

        /// <summary>From what a key sends. The keys F13 to F24 have a number of their own, so they work like any other.</summary>
        public static string FromRaw(int vk, int make, int flags) { return vk >= 0x7C && vk <= 0x87 ? "0:" + vk : "raw:" + vk + ":" + make + ":" + (flags & 6); }
    }

    /// <summary>Shortcuts that work in any program.</summary>
    public sealed class HotKeys : IDisposable
    {
        readonly HwndSource _window; readonly Action<string> _fired; readonly List<string> _on = new List<string>(); readonly Dictionary<string, string> _raw = new Dictionary<string, string>(); readonly Dictionary<string, int> _last = new Dictionary<string, int>();
        /// <summary>Actions whose keys belong to another program.</summary>
        public readonly HashSet<string> Taken = new HashSet<string>();
        /// <summary>One of the keys made for the laptop is in use, so they must be listened to.</summary>
        public bool Listens { get { return _raw.Count > 0; } }
        /// <summary>And one of them comes through the keyboard.</summary>
        public bool Typed { get { return _raw.Keys.Any(k => !k.StartsWith("hid:")); } }

        public HotKeys(Action<string> fired)
        {
            _fired = fired; _window = new HwndSource(new HwndSourceParameters("rig shortcuts") { ParentWindow = new IntPtr(-3), WindowStyle = 0, Width = 0, Height = 0 });
            _window.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) => { int i = (int)w; if (msg == 0x312 && i > 0 && i <= _on.Count) { handled = true; Fire(_on[i - 1]); } return IntPtr.Zero; });
        }

        public void Set(IEnumerable<Shortcut> all)
        {
            Clear();
            foreach (var s in all.Where(x => !string.IsNullOrEmpty(x.Keys)))
            {
                if (s.Keys.StartsWith("raw:") || s.Keys.StartsWith("hid:")) { _raw[s.Keys] = s.Action; continue; }
                int m, k; if (!Shortcut.Parse(s.Keys, out m, out k)) continue;
                _on.Add(s.Action); if (RegisterHotKey(_window.Handle, _on.Count, m | (k == 128 ? 0 : 0x4000), k)) continue; if (m == 0) _raw[s.Keys] = s.Action; else Taken.Add(s.Action); // 0x4000 = holding it down counts once. Fn+F1 may never say that it went up, so there the pause between two of them does it. A key without Ctrl or Alt can still be heard if another program has it.
            }
        }

        /// <summary>A key that types nothing went down. True if it is one of the shortcuts.</summary>
        public bool Raw(string code) { string action; if (!_raw.TryGetValue(code, out action)) return false; Fire(action); return true; }

        void Fire(string action) { int at, now = Environment.TickCount; if (_last.TryGetValue(action, out at) && unchecked(now - at) < 350) { _last[action] = now; return; } _last[action] = now; _fired(action); } // some of these keys arrive twice, or again and again while held

        public void Clear() { for (int i = 1; i <= _on.Count; i++) UnregisterHotKey(_window.Handle, i); _on.Clear(); _raw.Clear(); Taken.Clear(); }
        public void Dispose() { Clear(); _window.Dispose(); }
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, int mods, int vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    }
}
