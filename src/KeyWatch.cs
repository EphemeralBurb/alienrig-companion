using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace M15Control
{
    /// <summary>
    /// Tells the reactive lights which key went down, and the shortcuts when a key made for the laptop did. It listens to the keyboard only while a reactive preset is on or one of those keys needs it.
    /// Key presses are never written anywhere: they become a position on the keyboard and are forgotten when the light fades.
    /// </summary>
    public sealed class KeyWatch : IDisposable
    {
        readonly Action<Key> _down;
        readonly HashSet<Key> _held = new HashSet<Key>();  // to ignore auto-repeat
        readonly Func<int, int, int, Key> _find;
        readonly Action<string> _special;
        HwndSource _window;
        bool _test, _listening, _media;
        /// <summary>Gets the keys that type nothing, such as the ones made for the laptop, all the time. Null = nobody needs them.</summary>
        public Action<string> Laptop;
        /// <summary>Some of them come through the keyboard and not through the media keys.</summary>
        public bool Typed;
        public bool On { get; private set; }

        /// <summary>"special" is only used by Test Keys. It gets keys that do not type anything, such as the ones made for the laptop.</summary>
        public KeyWatch(Action<Key> down, Action<string> special = null, Func<int, int, int, Key> find = null) { _down = down; _special = special; _find = find ?? Find; }

        /// <summary>Call from the UI thread. Returns false if Windows refused.</summary>
        public bool Set(bool on, bool test = false)
        {
            if (on == On && test == _test && _listening == (on || test || Laptop != null && Typed) && _media == (test || Laptop != null)) return true;
            if (_window == null)
            {
                _window = new HwndSource(new HwndSourceParameters("m15 keys") { ParentWindow = new IntPtr(-3), WindowStyle = 0, Width = 0, Height = 0 });
                _window.AddHook(Hook);
            }
            _held.Clear();
            // Generic keyboard. 0x100 = also when another program is in front, 1 = stop listening.
            bool listen = on || test || Laptop != null && Typed;
            var d = new[] { new Device { Page = 1, Usage = 6, Flags = listen ? 0x100 : 1, Target = listen ? _window.Handle : IntPtr.Zero } };
            if (listen != _listening && !RegisterRawInputDevices(d, 1, Marshal.SizeOf(typeof(Device)))) return false;
            _listening = listen;
            // Media and brightness keys
            var m = new[] { new Device { Page = 12, Usage = 1, Flags = test || Laptop != null ? 0x100 : 1, Target = test || Laptop != null ? _window.Handle : IntPtr.Zero } };
            bool media = test || Laptop != null; if (media != _media) { _media = media; RegisterRawInputDevices(m, 1, Marshal.SizeOf(typeof(Device))); }
            On = on; _test = test;
            return true;
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg != 0xFF || !_listening && !_media) return IntPtr.Zero;
            Raw r; int size = Marshal.SizeOf(typeof(Raw));
            if (GetRawInputData(l, 0x10000003, out r, ref size, 24) <= 0) return IntPtr.Zero;
            if (r.Type == 2)
            {
                // Two counts, then the bytes the key sent
                var b = BitConverter.GetBytes((uint)r.Message); int n = Math.Min(4, (int)(r.Make | (uint)r.Flags << 16));
                if (n > 2 ? b[1] == 0 && b[2] == 0 : b[0] == 0 && b[1] == 0) return IntPtr.Zero; // it went up again; with three bytes, the first one is only a number of the report
                string sent = BitConverter.ToString(b, 0, Math.Max(1, n)); if (_test) { if (_special != null && Array.Exists(b, x => x > 1)) _special("media " + sent); } else if (Laptop != null) Laptop("hid:" + sent);
                return IntPtr.Zero;
            }
            if (r.Type != 1) return IntPtr.Zero;
            if (r.VKey == 0xFF && (r.Make == 0x2A || r.Make == 0x36) && (r.Flags & 2) != 0) return IntPtr.Zero; // the Shift that some keyboards send before Print Screen or the arrows; nobody pressed it
            Key k = _find(r.VKey, r.Make, r.Flags);
            bool down = (r.Flags & 1) == 0;
            if (k == null && down && Laptop != null && !_test && (r.VKey == 0xFF || r.VKey == 0 || r.VKey >= 0x7C && r.VKey <= 0x87 || r.VKey == 0xB6 || r.VKey == 0xB7)) { Laptop(Shortcut.FromRaw(r.VKey, r.Make, r.Flags)); return IntPtr.Zero; }
            if (!On && !_test) return IntPtr.Zero; // the keys that type are not looked at
            if (k == null) { if (_test && down && _special != null) _special("key 0x" + r.VKey.ToString("X2") + ", scan 0x" + r.Make.ToString("X2")); return IntPtr.Zero; }
            if (!down) _held.Remove(k); else if (_held.Add(k)) _down(k);
            return IntPtr.Zero;
        }

        /// <summary>
        /// The physical key, from its scan code. The virtual key would not do: it changes with the Windows input language,
        /// so in Spanish the key next to L would light up the one next to 1.
        /// </summary>
        public static Key Find(int vk, int make, int flags)
        {
            if ((flags & 4) != 0) return null; // Pause, which starts like Ctrl
            if (make == 0) return vk == 0 ? null : Layout.Keys.Find(k => k.Vk == vk); // volume keys may come without a scan code
            int scan = make | (flags & 2) << 7;
            return Layout.Keys.Find(k => k.Scan == scan);
        }
        public void Dispose() { if (_window == null) return; Laptop = null; Set(false); _window.Dispose(); _window = null; }

        [StructLayout(LayoutKind.Sequential)] struct Device { public ushort Page, Usage; public int Flags; public IntPtr Target; }
        [StructLayout(LayoutKind.Sequential, Size = 48)]
        struct Raw { public int Type, Size; public IntPtr Handle, W; public ushort Make, Flags, Reserved, VKey; public int Message, Extra; }
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(Device[] d, int n, int size);
        [DllImport("user32.dll")] static extern int GetRawInputData(IntPtr h, int command, out Raw r, ref int size, int header);
    }

    /// <summary>
    /// The laptop's own key for the keyboard lights, Fn+F7. It reaches Windows as F18, which no normal key sends,
    /// and it is up to a program such as this one to act on it.
    /// </summary>
    public sealed class LightKey : IDisposable
    {
        const int F18 = 0x81;
        int _at = Environment.TickCount - 1000;
        readonly HwndSource _window;
        public bool On { get; private set; }

        public bool Backup { get; private set; }

        public LightKey(Action pressed)
        {
            _window = new HwndSource(new HwndSourceParameters("m15 light key") { ParentWindow = new IntPtr(-3), WindowStyle = 0, Width = 0, Height = 0 });
            _window.AddHook((IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled) => { if (msg == 0x312) { handled = true; int now = Environment.TickCount; if (unchecked(now - _at) > 250) { _at = now; pressed(); } } return IntPtr.Zero; });
            // Not "once per press" (0x4000): the laptop may never report that the key went up, and then only the first press would count.
            On = RegisterHotKey(_window.Handle, 1, 0, F18);
            // Some keyboards keep Fn+F7 to themselves, so there is one that always reaches the app: Ctrl+Alt+F7.
            Backup = RegisterHotKey(_window.Handle, 2, 0x4003, 0x76);
        }

        /// <summary>Off, medium, high, off...</summary>
        public static int Next(int brightness) { return brightness <= 0 ? 50 : brightness <= 50 ? 100 : 0; }

        public void Dispose() { if (On) UnregisterHotKey(_window.Handle, 1); if (Backup) UnregisterHotKey(_window.Handle, 2); On = Backup = false; _window.Dispose(); }

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, int mods, int vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    }

    /// <summary>What each key types in the current Windows input language, to draw it on the on-screen keyboard.</summary>
    public static class KeyNames
    {
        /// <summary>Input language of the program in front, or zero.</summary>
        public static IntPtr Current() { int pid; return GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), out pid)); }

        /// <summary>One of the installed input languages by its layout number, such as 0x080A for Latin American. Zero if it is not installed.</summary>
        public static IntPtr Installed(int layout)
        {
            var all = new IntPtr[32]; int n = GetKeyboardLayoutList(32, all);
            for (int i = 0; i < n; i++) if ((all[i].ToInt64() >> 16 & 0xFFFF) == layout) return all[i];
            return IntPtr.Zero;
        }

        public static string Of(Key k, IntPtr language)
        {
            // Only the keys that type a character change with the language.
            if (language == IntPtr.Zero || k.X >= 15 || k.Label.Length != 1 || k.Scan == 0 || k.Scan > 0xFF) return k.Label;
            int vk = MapVirtualKeyEx(k.Scan, 3, language);
            var text = new System.Text.StringBuilder(8);
            // 4 = do not disturb an accent that is being typed. A negative result is an accent key.
            int n = vk == 0 ? 0 : ToUnicodeEx(vk, k.Scan, new byte[256], text, 8, 4, language);
            return n == 0 || text.Length == 0 || text[0] <= 32 ? k.Label : text.ToString(0, 1).ToUpperInvariant();
        }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(int thread);
        [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int n, [Out] IntPtr[] list);
        [DllImport("user32.dll")] static extern int MapVirtualKeyEx(int code, int type, IntPtr language);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ToUnicodeEx(int vk, int scan, byte[] state, System.Text.StringBuilder text, int size, int flags, IntPtr language);
    }
}