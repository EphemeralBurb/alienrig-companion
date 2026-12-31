using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace M15Control
{
    public sealed class Running
    {
        public int Id, Session; public string Exe = "", File_ = ""; public long Time, Born, Memory; // Time = processor time so far, in 100 ns
    }

    /// <summary>All the processes of one program together.</summary>
    public sealed class Busy
    {
        public string Exe, Name, File_ = ""; public double Cpu, Gpu; public long Memory; public List<int> Ids = new List<int>(); public bool System_, Window;
        /// <summary>A guess of its share of the power, from what it uses.</summary>
        public double Power { get { return Cpu + Gpu * 1.3; } }
        public string PowerWord { get { double p = Power; return p < 1 ? "Very Low" : p < 5 ? "Low" : p < 20 ? "Medium" : p < 50 ? "High" : "Very High"; } }
    }

    public interface IProcesses
    {
        List<Running> List();
        string FileOf(int id);
        /// <summary>Processes that have a window the user can see.</summary>
        HashSet<int> Windows();
        /// <summary>Asks its windows to close, as the X does.</summary>
        void Close(IEnumerable<int> ids);
        /// <summary>Ends it without asking. Returns what went wrong, or null.</summary>
        string End(IEnumerable<int> ids);
    }

    /// <summary>Groups the processes by program and measures them between two looks.</summary>
    public sealed class Usage
    {
        Dictionary<int, Running> _was = new Dictionary<int, Running>(); long _at; readonly Dictionary<string, OpenApp> _names = new Dictionary<string, OpenApp>(StringComparer.OrdinalIgnoreCase); readonly int _cores = Math.Max(1, Environment.ProcessorCount);
        static readonly HashSet<string> Never = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "System", "Idle", "ApplicationFrameHost", "Registry", "Memory Compression", "Secure System", "csrss", "wininit", "winlogon", "services", "lsass", "LsaIso", "smss", "svchost", "dwm", "explorer", "fontdrvhost", "MsMpEng", "audiodg", "sihost", "ctfmon", "taskhostw", "conhost", "RuntimeBroker", "dllhost", "WmiPrvSE", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "TextInputHost", "LogonUI", "spoolsv", "WUDFHost", "NVDisplay.Container", "SecurityHealthService" };

        /// <summary>Windows needs it, or it runs as a service. It is shown but cannot be closed here.</summary>
        public static bool Locked(string exe, int session, int id) { return Never.Contains(exe) || session == 0 || id == Process.GetCurrentProcess().Id; }

        /// <summary>"now" is a clock in 100 ns. The first look has no processor use yet.</summary>
        public List<Busy> Look(IProcesses sys, Dictionary<int, double> gpu, long now)
        {
            var all = sys.List(); double span = _at == 0 ? 0 : (now - _at) * (double)_cores; _at = now; var windows = sys.Windows(); var by = new Dictionary<string, Busy>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in all.Where(p => p.Id != 0))
            {
                Busy b; if (!by.TryGetValue(p.Exe, out b))
                {
                    OpenApp a; if (!_names.TryGetValue(p.Exe, out a)) { string f = p.File_ != "" ? p.File_ : sys.FileOf(p.Id); _names[p.Exe] = a = WindowsApps.Describe(p.Exe, f); if (f == "") a.Name = p.Exe; }
                    by[p.Exe] = b = new Busy { Exe = p.Exe, Name = a.Name, File_ = a.File_ };
                }
                Running was; if (span > 0 && _was.TryGetValue(p.Id, out was) && was.Born == p.Born) b.Cpu += Math.Max(0, p.Time - was.Time) * 100 / span;
                double g; if (gpu != null && gpu.TryGetValue(p.Id, out g)) b.Gpu = Math.Min(100, b.Gpu + g);
                b.Memory += p.Memory; b.Ids.Add(p.Id); b.System_ |= Locked(p.Exe, p.Session, p.Id); b.Window |= windows.Contains(p.Id);
            }
            _was = all.ToDictionary(p => p.Id); return by.Values.ToList();
        }
        public ImageSource Icon(string exe) { OpenApp a; return _names.TryGetValue(exe, out a) ? a.Icon : null; }

        /// <summary>One sentence about what is holding the laptop back. "limits" says which limits of this app are on, or is null.</summary>
        public static string Verdict(List<Busy> all, Load load, int cpuTemp, string limits, out string more)
        {
            var cpu = all.OrderByDescending(b => b.Cpu).FirstOrDefault(); var gpu = all.OrderByDescending(b => b.Gpu).FirstOrDefault(); var memory = all.Where(b => !b.System_).OrderByDescending(b => b.Memory).FirstOrDefault(); var say = new List<string>();
            if (load.Memory >= 88 && memory != null) say.Add("Memory is almost full, and " + memory.Name + " uses the most: " + Kit.Size(memory.Memory) + ".");
            if (cpuTemp >= 95) say.Add("The CPU is at " + cpuTemp + "°, so it slows itself down.");
            if (cpu != null && cpu.Cpu >= 20) say.Add(cpu.Name + " uses " + Math.Round(cpu.Cpu) + "% of the CPU.");
            if (gpu != null && gpu.Gpu >= 40) say.Add(gpu.Name + " uses " + Math.Round(gpu.Gpu) + "% of the GPU.");
            if (limits != null && load.Cpu >= 50) say.Add(limits);
            more = say.Count > 1 ? string.Join(" ", say.Skip(1)) : say.Count == 1 ? "Close it if you do not need it now." : limits ?? "No program uses much right now."; if (say.Count == 1 && (say[0] == limits || say[0].StartsWith("The CPU is"))) more = "";
            return say.Count == 0 ? "Nothing is slowing the laptop down." : say[0];
        }
    }

    public sealed class FakeProcesses : IProcesses
    {
        long _t; public readonly List<string> Did = new List<string>(); public readonly HashSet<string> Gone = new HashSet<string>(); public bool Stubborn = true;
        static readonly string[] Lines = { "blender|11|180000000|9400|1|C:\\Blender\\blender.exe|w", "chrome|12|21000000|1900|1||w", "chrome|13|9000000|2400|1||", "Discord|14|4000000|610|1||w", "Spotify|15|2500000|420|1||w", "steam|16|900000|380|1||w", "Code|17|3200000|1250|1||w", "OneDrive|18|600000|190|1||", "svchost|19|5200000|760|0||", "MsMpEng|20|7000000|310|0||", "explorer|21|1200000|240|1||w", "dwm|22|3000000|190|1||" };
        static readonly string[] Names = { "blender=Blender", "chrome=Google Chrome", "Code=Visual Studio Code", "steam=Steam", "svchost=Windows Services", "MsMpEng=Microsoft Defender", "explorer=Windows Explorer", "dwm=Desktop Window Manager", "OneDrive=Microsoft OneDrive" };
        public static string Friendly(string exe) { var n = Names.FirstOrDefault(x => x.StartsWith(exe + "=")); return n == null ? exe : n.Substring(exe.Length + 1); }
        /// <summary>Each look finds two more seconds of work.</summary>
        public List<Running> List() { _t++; int cores = Math.Max(1, Environment.ProcessorCount); return Lines.Select(l => l.Split('|')).Where(p => !Gone.Contains(p[0])).Select(p => new Running { Exe = p[0], Id = int.Parse(p[1]), Time = _t * long.Parse(p[2]) * cores / 20, Memory = long.Parse(p[3]) << 20, Session = int.Parse(p[4]) }).ToList(); }
        public string FileOf(int id) { return ""; }
        public HashSet<int> Windows() { return new HashSet<int>(Lines.Select(l => l.Split('|')).Where(p => p[6] == "w" && !Gone.Contains(p[0])).Select(p => int.Parse(p[1]))); }
        string Of(IEnumerable<int> ids) { return Lines.Select(l => l.Split('|')).First(p => ids.Contains(int.Parse(p[1])))[0]; }
        public void Close(IEnumerable<int> ids) { string n = Of(ids); Did.Add("close " + n); if (n != "blender" || !Stubborn) Gone.Add(n); }
        public string End(IEnumerable<int> ids) { string n = Of(ids); Did.Add("end " + n); Gone.Add(n); return null; }
    }

    public sealed class WindowsProcesses : IProcesses
    {
        int _size = 1 << 20;

        /// <summary>Asks Windows for the whole list in one call, which is far cheaper than opening each process.</summary>
        public List<Running> List()
        {
            for (int tries = 0; tries < 6; tries++)
            {
                IntPtr m = Marshal.AllocHGlobal(_size);
                try
                {
                    int need; uint r = NtQuerySystemInformation(5, m, _size, out need); if (r == 0xC0000004) { _size = Math.Max(_size * 2, need + 65536); continue; }
                    if (r != 0) break; var list = new List<Running>(); IntPtr p = m;
                    while (true)
                    {
                        int next = Marshal.ReadInt32(p), length = Marshal.ReadInt16(p, 56); IntPtr name = Marshal.ReadIntPtr(p, 64); long mine = Marshal.ReadInt64(p, 8), set = Marshal.ReadInt64(p, 144);
                        string exe = name == IntPtr.Zero || length <= 0 ? "" : Marshal.PtrToStringUni(name, length / 2); if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) exe = exe.Substring(0, exe.Length - 4);
                        var x = new Running { Id = (int)Marshal.ReadIntPtr(p, 80), Session = Marshal.ReadInt32(p, 100), Born = Marshal.ReadInt64(p, 32), Time = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48), Memory = mine > 0 ? mine : set, Exe = exe }; if (x.Exe == "") x.Exe = x.Id == 0 ? "Idle" : "System"; list.Add(x);
                        if (next == 0) return list; p += next;
                    }
                }
                finally { Marshal.FreeHGlobal(m); }
            }
            return new List<Running>();
        }

        public string FileOf(int id) { return WindowsApps.PathOf(id); }

        static List<KeyValuePair<IntPtr, int>> All()
        {
            var list = new List<KeyValuePair<IntPtr, int>>(); EnumWindows((h, l) => { int id; if (IsWindowVisible(h) && GetWindow(h, 4) == IntPtr.Zero && GetWindowTextLength(h) > 0) { GetWindowThreadProcessId(h, out id); list.Add(new KeyValuePair<IntPtr, int>(h, id)); } return true; }, IntPtr.Zero); return list;
        }
        public HashSet<int> Windows() { return new HashSet<int>(All().Select(w => w.Value)); }
        public void Close(IEnumerable<int> ids) { var mine = new HashSet<int>(ids); foreach (var w in All().Where(w => mine.Contains(w.Value))) PostMessage(w.Key, 0x10, IntPtr.Zero, IntPtr.Zero); }
        public string End(IEnumerable<int> ids)
        {
            string bad = null; foreach (int id in ids) try { using (var p = Process.GetProcessById(id)) p.Kill(); } catch (ArgumentException) { } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception e) { bad = e.Message; } return bad;
        }

        delegate bool Each(IntPtr h, IntPtr l);
        [DllImport("ntdll.dll")] static extern uint NtQuerySystemInformation(int what, IntPtr buffer, int size, out int need);
        [DllImport("user32.dll")] static extern bool EnumWindows(Each f, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int what);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr h);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int id);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    }

    /// <summary>The Activity page. It only looks while it is on screen.</summary>
    sealed class ActivityPanel
    {
        readonly IProcesses _sys; readonly Usage _use = new Usage(); readonly Func<string> _limits; readonly Action<string> _log; readonly Grid _view = new Grid(); readonly TextBlock _head = Kit.H("Looking…", 20), _more = Kit.Gray(""); readonly StackPanel _rows = new StackPanel(); readonly TextBlock[] _stats = new TextBlock[4]; public readonly Ask Ask = new Ask();
        List<Busy> _last = new List<Busy>(); string _sort = "cpu"; readonly HashSet<string> _asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase); readonly Dictionary<string, Row> _shown = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase); bool _busy;
        public FrameworkElement View { get { return _view; } } public FrameworkElement Top { get { return (FrameworkElement)_view.Children[1]; } } public FrameworkElement List { get { return (FrameworkElement)_view.Children[2]; } } public List<Busy> Last { get { return _last; } }
        const int Most = 14;

        sealed class Row { public Border Box; public TextBlock Cpu, Gpu, Memory, Power, Note; public Button Close; }

        public ActivityPanel(IProcesses sys, Func<string> limits, Action<string> log)
        {
            _sys = sys; _limits = limits; _log = log; for (int i = 0; i < 3; i++) _view.RowDefinitions.Add(new RowDefinition { Height = i == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            var sort = Kit.Pills("activity", new[] { new[] { "cpu", "CPU" }, new[] { "gpu", "GPU" }, new[] { "memory", "Memory" }, new[] { "power", "Battery", "Estimated from the processor and graphics that each program uses." } }, "cpu", v => { _sort = v; Draw_(); }); sort.Width = 320; sort.Background = Draw.B(0x17181C);
            _view.Children.Add(new DockPanel { Height = 40, Margin = new Thickness(2, 0, 0, 10), Children = { Kit.At(sort, Dock.Right), Kit.At(Kit.Line("Sort By", Kit.Soft), Dock.Right, 0, 0, 10), Kit.Title("Activity") } });
            var stats = new UniformGrid { Rows = 1, Width = 380 }; string[] names = { "CPU", "GPU", "Memory", "CPU Power" }; for (int i = 0; i < 4; i++) { _stats[i] = new TextBlock { Text = "–", FontSize = 18, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right }; var under = Kit.Gray(names[i], 12); under.HorizontalAlignment = HorizontalAlignment.Right; stats.Children.Add(new StackPanel { Children = { _stats[i], under } }); }
            _head.TextWrapping = TextWrapping.Wrap; _more.Margin = new Thickness(0, 3, 0, 0); _view.Children.Add(Kit.Cell(Kit.Card(new DockPanel { MinHeight = 52, Children = { Kit.At(stats, Dock.Right, 20), new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _head, _more } } } }, 0, 0, 0, 14), 1, 0));
            var titles = Columns(); titles.Margin = new Thickness(12, 0, 22, 6); titles.Children.Add(Kit.Cell(Kit.Gray("Program", 12), 0, 1)); for (int i = 0; i < 4; i++) { var t = Kit.Gray(new[] { "CPU", "GPU", "Memory", "Battery Use" }[i], 12); t.HorizontalAlignment = HorizontalAlignment.Right; titles.Children.Add(Kit.Cell(t, 0, i + 2)); }
            _view.Children.Add(Kit.Cell(Kit.Card(new DockPanel { Children = { Kit.At(titles, Dock.Top, 12, 0, 12, 6), Kit.Scroll(_rows) } }), 2, 0)); _view.Children.Add(Ask); Grid.SetRowSpan(Ask, 3);
        }

        static Grid Columns() { var g = new Grid(); foreach (double w in new double[] { 44, 0, 70, 70, 86, 96, 96 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) }); return g; }

        /// <summary>One look at everything. "load" is what the laptop uses in total.</summary>
        public async Task Look(Load load, Dictionary<int, double> gpu, int cpuTemp)
        {
            if (_busy) return; _busy = true;
            try { long now = Stopwatch.GetTimestamp() * 10000000 / Stopwatch.Frequency; if (_sys is FakeProcesses) now = _fake += 20000000; _last = await Task.Run(() => _use.Look(_sys, gpu, now)); } finally { _busy = false; }
            if (_sys is FakeProcesses) foreach (var b in _last) b.Name = FakeProcesses.Friendly(b.Exe);
            var c = System.Globalization.CultureInfo.InvariantCulture; Func<double, string, string> n = (v, u) => v < 0 ? "–" : Math.Round(v).ToString(c) + u; _stats[0].Text = n(load.Cpu, "%"); _stats[1].Text = n(load.Gpu, "%"); _stats[2].Text = n(load.Memory, "%"); _stats[3].Text = n(load.Watts, " W");
            string more; _head.Text = Usage.Verdict(_last, load, cpuTemp, _limits(), out more); _more.Text = more; _more.Visibility = more == "" ? Visibility.Collapsed : Visibility.Visible; Draw_();
        }
        long _fake;

        double Rank(Busy b) { return _sort == "gpu" ? b.Gpu * 1e6 + b.Cpu : _sort == "memory" ? b.Memory : _sort == "power" ? b.Power : b.Cpu * 1e6 + b.Memory / 1048576.0; }

        /// <summary>Rows move only when their order really changed, so a button does not run away from the mouse.</summary>
        void Draw_()
        {
            if (_rows.IsMouseOver && _shown.Count > 0) { foreach (var b in _last) { Row r; if (_shown.TryGetValue(b.Exe, out r)) Fill(r, b); } foreach (var gone in _shown.Keys.Where(k => !_last.Any(b => b.Exe.Equals(k, StringComparison.OrdinalIgnoreCase))).ToList()) { _rows.Children.Remove(_shown[gone].Box); _shown.Remove(gone); } return; }
            var top = _last.OrderByDescending(Rank).Take(Most).ToList(); var want = new HashSet<string>(top.Select(b => b.Exe), StringComparer.OrdinalIgnoreCase); foreach (var k in _shown.Keys.Where(k => !want.Contains(k)).ToList()) { _rows.Children.Remove(_shown[k].Box); _shown.Remove(k); }
            for (int i = 0; i < top.Count; i++) { Row r; if (!_shown.TryGetValue(top[i].Exe, out r)) _shown[top[i].Exe] = r = Make(top[i]); Fill(r, top[i]); if (i >= _rows.Children.Count || _rows.Children[i] != r.Box) { _rows.Children.Remove(r.Box); _rows.Children.Insert(Math.Min(i, _rows.Children.Count), r.Box); } }
        }

        Row Make(Busy b)
        {
            var g = Columns(); var r = new Row(); g.Children.Add(new Border { HorizontalAlignment = HorizontalAlignment.Left, Child = Kit.Badge(b.Name, _use.Icon(b.Exe), 30) }); var name = Kit.Line(b.Name); name.FontWeight = FontWeights.SemiBold; name.ToolTip = b.File_ == "" ? b.Exe + ".exe" : b.File_; r.Note = Kit.Line("", Kit.Soft); r.Note.FontSize = 12;
            g.Children.Add(Kit.Cell(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, r.Note } }, 0, 1));
            Func<int, TextBlock> cell = i => { var t = Kit.Line(""); t.HorizontalAlignment = HorizontalAlignment.Right; g.Children.Add(Kit.Cell(t, 0, i)); return t; }; r.Cpu = cell(2); r.Gpu = cell(3); r.Memory = cell(4); r.Power = cell(5);
            r.Close = Kit.Flat("Close", () => Close(b.Exe)); r.Close.HorizontalAlignment = HorizontalAlignment.Right; r.Close.MinWidth = 72; g.Children.Add(Kit.Cell(r.Close, 0, 6)); r.Box = Kit.Box(g, 6); r.Box.Padding = new Thickness(12, 7, 10, 7); return r;
        }

        static readonly int Me = System.Diagnostics.Process.GetCurrentProcess().Id;
        void Fill(Row r, Busy b)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture; Func<double, string> p = v => v < 0.05 ? "–" : v.ToString(v < 10 ? "0.0" : "0", c) + "%"; r.Cpu.Text = p(b.Cpu); r.Gpu.Text = p(b.Gpu); r.Memory.Text = Kit.Size(b.Memory); r.Power.Text = b.PowerWord;
            Action<TextBlock, string, bool> mark = (t, id, hot) => { t.Foreground = Draw.B(hot ? Kit.Warn : _sort == id ? Kit.Text : Kit.Soft); t.FontWeight = _sort == id ? FontWeights.SemiBold : FontWeights.Normal; };
            mark(r.Cpu, "cpu", b.Cpu >= 20); mark(r.Gpu, "gpu", b.Gpu >= 40); mark(r.Memory, "memory", b.Memory >= 6L << 30); mark(r.Power, "power", b.Power >= 20);
            bool still = _asked.Contains(b.Exe) && !b.System_; r.Close.Visibility = b.System_ ? Visibility.Hidden : Visibility.Visible; r.Close.Content = Ui.T(still ? "End It" : "Close"); r.Note.Foreground = Draw.B(still ? Kit.Warn : Kit.Soft);
            r.Note.Text = Ui.T(still ? "Still open. It may be asking you to save." : b.Ids.Contains(Me) ? "This app" : b.System_ ? "Part of Windows or a service" : b.Ids.Count > 1 ? b.Ids.Count + " processes" : b.Window ? "Open window" : "In the background");
        }

        Busy Find(string exe) { return _last.FirstOrDefault(x => x.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase)); }

        async void Close(string exe)
        {
            var b = Find(exe); if (b == null || b.System_) return; bool end = _asked.Contains(exe) || !b.Window;
            if (!await Ask.Show((end ? "End " : "Close ") + b.Name + "?", end ? (b.Window ? "It did not close when asked. " : "It has no window to close. ") + "Ending it is immediate: anything that is not saved is lost." + (b.Ids.Count > 1 ? " It ends all " + b.Ids.Count + " processes called " + exe + ", also any that another program started." : "") : "It closes as if you pressed its X, so it can still ask you to save. A render or a download in it stops.", end ? "End It" : "Close")) return;
            b = Find(exe); if (b == null) return; var ids = b.Ids.ToList(); // only the processes seen under that name a moment ago
            if (end) { string bad = await Task.Run(() => _sys.End(Same(exe, ids))); _log("activity: end " + exe + (bad == null ? "" : ", " + bad)); _asked.Remove(exe); if (bad != null) { var t = Ask.Show("It Could Not Be Ended", bad, "OK", false); } return; }
            await Task.Run(() => _sys.Close(Same(exe, ids))); _log("activity: close " + exe); await Task.Delay(_sys is FakeProcesses ? 300 : 5000);
            var now = await Task.Run(() => _sys.List()); if (now.Any(p => ids.Contains(p.Id) && p.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase))) _asked.Add(exe); else _asked.Remove(exe);
        }

        /// <summary>A number can be given to another program after the first one ends, so the name is checked again just before.</summary>
        List<int> Same(string exe, List<int> ids) { return _sys.List().Where(p => ids.Contains(p.Id) && p.Exe.Equals(exe, StringComparison.OrdinalIgnoreCase) && !Usage.Locked(p.Exe, p.Session, p.Id)).Select(p => p.Id).ToList(); }

        /// <summary>A program that closed later is not marked the next time.</summary>
        public void Forget() { _asked.RemoveWhere(e => Find(e) == null); }
    }
}
