using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace M15Control
{
    public interface IFrames : IDisposable
    {
        /// <summary>Starts or stops listening. Nothing runs while it is off.</summary>
        void Run(bool on);
        /// <summary>Frames in the last second of the program in front, -1 = it draws none, or nobody knows. Meant to be asked about once a second.</summary>
        int Fps();
        /// <summary>Why it does not work, null = it does.</summary>
        string Bad { get; }
    }

    public sealed class FakeFrames : IFrames { public int Now = 144; public bool On; public string Bad { get { return null; } } public void Run(bool on) { On = on; } public int Fps() { return On ? Now : -1; } public void Dispose() { On = false; } }

    /// <summary>The frames each program finished, by the time they were shown.</summary>
    public sealed class FrameCount
    {
        const long Second = 10000000; readonly Dictionary<long, Queue<long>>[] _by = { new Dictionary<long, Queue<long>>(), new Dictionary<long, Queue<long>>() }; readonly Dictionary<long, int> _owner = new Dictionary<long, int>();

        /// <summary>"core" = seen by the graphics core of Windows, which also sees Vulkan and OpenGL. The others come from DirectX itself, one line per surface.</summary>
        public void Add(bool core, int pid, long surface, long at)
        {
            long key = core ? pid : pid ^ surface * 31; lock (_owner) { Queue<long> q; var by = _by[core ? 1 : 0]; if (!by.TryGetValue(key, out q)) by[key] = q = new Queue<long>(); _owner[key] = pid; q.Enqueue(at); while (q.Count > 0 && at - q.Peek() > 4 * Second) q.Dequeue(); }
        }

        /// <summary>In the second that ends at "end". A program can have more than one surface: the fastest is the game. The core counts only if DirectX says nothing, or each frame would count twice.</summary>
        public int Of(int pid, long end)
        {
            lock (_owner)
            {
                foreach (var by in _by) { int n = by.Where(q => _owner[q.Key] == pid).Select(q => q.Value.Count(t => t > end - Second && t <= end)).DefaultIfEmpty(0).Max(); if (n > 0) return n; }
                return -1;
            }
        }

        public List<int> Programs { get { lock (_owner) return _owner.Values.Distinct().ToList(); } }

        /// <summary>Programs that stopped drawing are forgotten.</summary>
        public void Clean(long now)
        {
            lock (_owner) { foreach (var by in _by) foreach (long k in by.Where(q => q.Value.Count == 0 || now - q.Value.Last() > 5 * Second).Select(q => q.Key).ToList()) by.Remove(k); foreach (long k in _owner.Keys.Where(k => !_by[0].ContainsKey(k) && !_by[1].ContainsKey(k)).ToList()) _owner.Remove(k); }
        }
    }

    /// <summary>
    /// Listens to the notes that Windows itself takes when a program shows a frame (Event Tracing, the same source as PresentMon). Nothing is put inside the game, and no driver is needed.
    /// The numbers of the events and the places in memory are those of the Windows SDK, 64 bits.
    /// </summary>
    public sealed class EtwFrames : IFrames
    {
        const string Name = "AlienRig FPS"; const int Properties = 120, LogFile = 448;
        static readonly Guid Dxgi = new Guid("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9"), D3d9 = new Guid("783ACA0A-790E-4D7F-8451-AA850511C6B9"), Core = new Guid("802EC45A-1E99-4B83-9920-87C98277BA9D");
        readonly object _lock = new object(); readonly FrameCount _count = new FrameCount(); readonly EventCallback _heard; ulong _session, _reader; bool _on; long _asked;
        public string Bad { get; private set; }
        public EtwFrames() { _heard = Heard; }

        public void Run(bool on)
        {
            lock (_lock)
            {
                if (on == _on) return; _on = on; if (!on) { Close(); return; }
                try { Open(); } catch (Exception e) { if (!(e is EntryPointNotFoundException) && !(e is DllNotFoundException)) throw; Bad = "not in this Windows"; } if (Bad != null) Close();
            }
        }

        void Open()
        {
            Bad = null; Drop(); int e = 0; ulong s = 0; WithProperties(p => e = StartTrace(out s, Name, p)); if (e != 0) { Bad = "start " + e; return; } _session = s;
            e = Listen(Dxgi, 2, 42, 55); int e2 = Listen(D3d9, 2, 1), e3 = Listen(Core, 0x8000000, 184); if (e != 0 && e3 != 0) { Bad = "listen " + e + " " + e2 + " " + e3; return; }
            IntPtr f = Block(LogFile), name = Marshal.StringToHGlobalUni(Name);
            try { Marshal.WriteIntPtr(f, 8, name); Marshal.WriteInt32(f, 28, 0x10000100); Marshal.WriteIntPtr(f, 424, Marshal.GetFunctionPointerForDelegate(_heard)); _reader = OpenTrace(f); if (_reader == ulong.MaxValue) { _reader = 0; Bad = "read " + Marshal.GetLastWin32Error(); return; } }
            finally { Marshal.FreeHGlobal(f); Marshal.FreeHGlobal(name); }
            ulong r = _reader; new Thread(() => { ProcessTrace(new[] { r }, 1, IntPtr.Zero, IntPtr.Zero); GC.KeepAlive(_heard); }) { IsBackground = true, Name = "frames" }.Start(); // it returns when the session ends
        }

        /// <summary>Only the events with these numbers, so a game with many frames costs nothing else.</summary>
        int Listen(Guid provider, ulong keyword, params int[] ids)
        {
            IntPtr list = Block(4 + 2 * ids.Length), filter = Block(16), p = Block(48);
            try
            {
                Marshal.WriteByte(list, 0, 1); Marshal.WriteInt16(list, 2, (short)ids.Length); for (int i = 0; i < ids.Length; i++) Marshal.WriteInt16(list, 4 + 2 * i, (short)ids[i]);
                Marshal.WriteIntPtr(filter, 0, list); Marshal.WriteInt32(filter, 8, 4 + 2 * ids.Length); Marshal.WriteInt32(filter, 12, unchecked((int)0x80000200));
                Marshal.WriteInt32(p, 0, 2); Marshal.WriteIntPtr(p, 32, filter); Marshal.WriteInt32(p, 40, 1);
                int e = EnableTraceEx2(_session, ref provider, 1, 4, keyword, 0, 0, p); return e == 0 ? 0 : EnableTraceEx2(_session, ref provider, 1, 4, keyword, 0, 0, IntPtr.Zero);
            }
            finally { Marshal.FreeHGlobal(list); Marshal.FreeHGlobal(filter); Marshal.FreeHGlobal(p); }
        }

        void Heard(IntPtr r)
        {
            try // an error must never reach Windows
            {
                var who = (Guid)Marshal.PtrToStructure(new IntPtr(r.ToInt64() + 24), typeof(Guid)); int id = (ushort)Marshal.ReadInt16(r, 40), pid = Marshal.ReadInt32(r, 12); long at = Marshal.ReadInt64(r, 16);
                bool dxgi = who == Dxgi && (id == 42 || id == 55), nine = who == D3d9 && id == 1, core = who == Core && id == 184; if (!dxgi && !nine && !core) return;
                long surface = 0; if (!core) { int size = (Marshal.ReadInt16(r, 4) & 0x20) != 0 ? 4 : 8, n = (ushort)Marshal.ReadInt16(r, 86); var d = Marshal.ReadIntPtr(r, 96); if (d != IntPtr.Zero && n >= size + 4) { surface = size == 4 ? (uint)Marshal.ReadInt32(d) : Marshal.ReadInt64(d); if (dxgi && (Marshal.ReadInt32(d, size) & 1) != 0) return; } } // 1 = only a test, nothing is shown
                _count.Add(core, pid, surface, at);
            }
            catch (Exception) { }
        }

        /// <summary>The events arrive in packs, so each time the last pack is asked for, and the second before it is counted.</summary>
        public int Fps()
        {
            lock (_lock)
            {
                if (!_on || Bad != null) return -1; long end = _asked, now = DateTime.UtcNow.ToFileTimeUtc(); _asked = now; WithProperties(p => ControlTrace(_session, null, p, 3)); _count.Clean(now);
                return end == 0 || now - end > 40000000 ? -1 : _count.Of(Front(), end);
            }
        }

        /// <summary>The program of the window in front. Apps from the Store live inside a frame of Windows.</summary>
        static int Front() { int id; var h = GetForegroundWindow(); var inside = FindWindowEx(h, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null); GetWindowThreadProcessId(inside == IntPtr.Zero ? h : inside, out id); return id; }

        void Close() { if (_session != 0) { WithProperties(p => ControlTrace(_session, null, p, 1)); _session = 0; } if (_reader != 0) { CloseTrace(_reader); _reader = 0; } _asked = 0; }
        /// <summary>Windows keeps a session after a crash, so an old one is ended before the next.</summary>
        public static void Drop() { try { WithProperties(p => ControlTrace(0, Name, p, 1)); } catch (EntryPointNotFoundException) { } catch (DllNotFoundException) { } }
        public void Dispose() { Run(false); }

        /// <summary>For "--frames file": listens for five seconds and writes who draws how much, to see whether this works on a laptop.</summary>
        public static int Check(string file)
        {
            var lines = new List<string>();
            using (var f = new EtwFrames())
            {
                f.Run(true); if (f.Bad == null) for (int i = 0; i < 5; i++) { f.Fps(); Thread.Sleep(1000); } lines.Add("state: " + (f.Bad ?? "ok")); long end = DateTime.UtcNow.ToFileTimeUtc() - 15000000;
                foreach (int id in f._count.Programs) { string name; try { using (var p = System.Diagnostics.Process.GetProcessById(id)) name = p.ProcessName; } catch (ArgumentException) { continue; } int n = f._count.Of(id, end); if (n > 0) lines.Add(name + ": " + n + " per second"); }
            }
            System.IO.File.WriteAllLines(file, lines); return 0;
        }

        static IntPtr Block(int size) { var p = Marshal.AllocHGlobal(size); for (int i = 0; i < size; i++) Marshal.WriteByte(p, i, 0); return p; }
        static void WithProperties(Action<IntPtr> use)
        {
            int size = Properties + 1024; var p = Block(size);
            try { Marshal.WriteInt32(p, 0, size); Marshal.WriteInt32(p, 40, 1); Marshal.WriteInt32(p, 44, 0x20000); Marshal.WriteInt32(p, 48, 64); Marshal.WriteInt32(p, 64, 0x100); Marshal.WriteInt32(p, 68, 1); Marshal.WriteInt32(p, 116, Properties); use(p); } finally { Marshal.FreeHGlobal(p); }
        }

        delegate void EventCallback(IntPtr record);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "StartTraceW")] static extern int StartTrace(out ulong session, string name, IntPtr properties);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, EntryPoint = "ControlTraceW")] static extern int ControlTrace(ulong session, string name, IntPtr properties, int what);
        [DllImport("advapi32.dll")] static extern int EnableTraceEx2(ulong session, ref Guid provider, int control, byte level, ulong any, ulong all, int timeout, IntPtr parameters);
        [DllImport("advapi32.dll", EntryPoint = "OpenTraceW", SetLastError = true)] static extern ulong OpenTrace(IntPtr file);
        [DllImport("advapi32.dll")] static extern int ProcessTrace(ulong[] readers, int count, IntPtr from, IntPtr to);
        [DllImport("advapi32.dll")] static extern int CloseTrace(ulong reader);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int id);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "FindWindowExW")] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string type, string title);
    }
}
