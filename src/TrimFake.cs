#if DEMO
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RigTrim
{
    /// <summary>A made-up laptop for the demo and the tests. Nothing here touches Windows.</summary>
    public sealed class FakeSystem : ISystem
    {
        public readonly List<Target> Things = new List<Target>();
        public readonly Dictionary<string, List<string>> Needs = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Change> Saved = new Dictionary<string, Change>();
        public readonly HashSet<string> Refuse = new HashSet<string>(), Ignore = new HashSet<string>(), Stuck = new HashSet<string>();
        public readonly List<string> Steps = new List<string>();
        public string NetworkService; public int Pause; long _used = 9L << 30;

        public FakeSystem(bool full = true)
        {
            if (!full) return; Pause = 60;
            Run("HKLM\\Run\\SecurityHealth", "SecurityHealth", "Microsoft Corporation", @"C:\Windows\System32\SecurityHealthSystray.exe");
            Run("HKLM\\Run\\RtkAudUService", "Realtek HD Audio Universal Service", "Realtek Semiconductor", @"C:\Windows\System32\RtkAudUService64.exe -background");
            Run("HKLM\\Run32\\DSATray", "Intel Driver & Support Assistant Tray", "Intel", "\"C:\\Program Files (x86)\\Intel\\Driver and Support Assistant\\DSATray.exe\"");
            Run("HKCU\\Run\\Steam", "Steam", "Valve Corporation", "\"C:\\Program Files (x86)\\Steam\\steam.exe\" -silent");
            Run("HKCU\\Run\\Discord", "Discord", "Discord Inc.", @"C:\Users\Demo\AppData\Local\Discord\Update.exe --processStart Discord.exe");
            Run("HKCU\\Run\\OneDrive", "OneDrive", "Microsoft Corporation", @"C:\Program Files\Microsoft OneDrive\OneDrive.exe /background");
            Run("HKCU\\Run\\MicrosoftEdgeAutoLaunch_1A2B", "MicrosoftEdgeAutoLaunch_1A2B", "Microsoft Corporation", "\"C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe\" --no-startup-window");
            Add(Kind.Folder, "HKCU\\StartupFolder\\Sketch Sync.lnk", "Sketch Sync", "Sample Software", @"C:\Program Files\Sketch Sync\sync.exe", "-");
            Add(Kind.Store, "RivetNetworks.KillerControlCenter_rh07ty8m5nkag\\Startup", "Intel Killer Performance Suite", "Microsoft Store App", "", "2");
            Add(Kind.Store, "Claude_pzs8sxrjxfjjc\\ClaudeStartup", "Claude", "Microsoft Store App", "", "2");
            foreach (string list in new[] { "Run", "Run32" }) Run("HKLM\\" + list + "\\iGoSwServer", "Audio SW Server/API library", "Intelligo Technology Inc.", @"C:\Windows\System32\DriverStore\igoaudioservice\iGoSwServer.exe");
            Add(Kind.Task, "\\BloatRemoval", "BloatRemoval", "", "powershell.exe -ExecutionPolicy Bypass -File \"C:\\ProgramData\\Tools\\bloat.ps1\"", "1");
            Add(Kind.Task, "\\Night Copy", "Night Copy", "", "cmd.exe /c \"C:\\Scripts\\copy.bat\"", "1");
            Add(Kind.Task, "\\MSIAfterburner", "MSIAfterburner", "", @"C:\Program Files (x86)\MSI Afterburner\MSIAfterburner.exe /s", "1");
            Run("HKCU\\Run\\Old Player", "Old Player", "", @"C:\Program Files\Old Player\player.exe").Missing = true;
            Service("DSAService", "Intel(R) Driver & Support Assistant", "Intel", @"C:\Program Files (x86)\Intel\Driver and Support Assistant\DSAService.exe", 2, true, 61, true);
            Service("DSAUpdateService", "Intel(R) Driver & Support Assistant Updater", "Intel", @"C:\Program Files (x86)\Intel\Driver and Support Assistant\DSAUpdateService.exe", 2, true, 38, true);
            Service("Killer Network Service", "Killer Network Service", "Intel", @"C:\Windows\System32\drivers\Intel\ICPS\KillerNetworkService.exe", 2, true, 74);
            Service("Killer Analytics Service", "Killer Analytics Service", "Intel", @"C:\Windows\System32\drivers\Intel\ICPS\KillerAnalyticsService.exe", 2, true, 42);
            Service("KAPSService", "Killer Smart AP Selection Service", "Intel", @"C:\Windows\System32\drivers\Intel\ICPS\KAPSService.exe", 2, true, 17);
            Service("DiagTrack", "Connected User Experiences and Telemetry", "Microsoft Corporation", @"%SystemRoot%\System32\diagtrack.dll", 2, true, 48);
            Service("MapsBroker", "Downloaded Maps Manager", "Microsoft Corporation", @"%SystemRoot%\System32\moshost.dll", 2, false, 0, true);
            Service("Spooler", "Print Spooler", "Microsoft Corporation", @"%SystemRoot%\System32\spoolsv.exe", 2, true, 14);
            Service("WSearch", "Windows Search", "Microsoft Corporation", @"%SystemRoot%\System32\SearchIndexer.exe", 2, true, 57, true);
            Service("lfsvc", "Geolocation Service", "Microsoft Corporation", @"%SystemRoot%\System32\lfsvc.dll", 3, true, 9);
            Service("SysMain", "SysMain", "Microsoft Corporation", @"%SystemRoot%\System32\sysmain.dll", 2, true, 88);
            Service("Winmgmt", "Windows Management Instrumentation", "Microsoft Corporation", @"%SystemRoot%\System32\wbem\WMIsvc.dll", 2, true, 21);
            Service("WlanSvc", "WLAN AutoConfig", "Microsoft Corporation", @"%SystemRoot%\System32\wlansvc.dll", 2, true, 19);
            Service("Audiosrv", "Windows Audio", "Microsoft Corporation", @"%SystemRoot%\System32\Audiosrv.dll", 2, true, 23);
            Service("Fax", "Fax", "Microsoft Corporation", @"%SystemRoot%\System32\fxssvc.exe", 3, false, 0);
            Service("NVDisplay.ContainerLocalSystem", "NVIDIA Display Container LS", "NVIDIA Corporation", @"C:\Windows\System32\DriverStore\NVDisplay.Container.exe", 2, true, 52);
            Service("Steam Client Service", "Steam Client Service", "Valve Corporation", @"C:\Program Files (x86)\Common Files\Steam\steamservice.exe", 3, false, 0);
            Service("SketchLicense", "Sketch License Server", "Sample Software", @"C:\Program Files\Sketch Sync\license.exe", 2, true, 33);
            foreach (var t in Tweaks.All) Things.Add(Tweaks.Make(t, t.Id == "AdId" ? "0|d0" : "1|" + string.Join(";", t.Values.Select(v => "-"))));
            Things.First(t => t.Id == "Steam Client Service").About = "Steam Client Service monitors and updates Steam content";
        }

        public Target Add(Kind k, string id, string name, string company, string path, string state) { var t = new Target { Kind = k, Id = id, Name = name, Company = company, Path = path, State = state }; if (k != Kind.Service && path != "") { Explain.Locate(t, WindowsSystem.Exe(path), path); t.Missing = false; } Things.Add(t); return t; }
        public Target Run(string id, string name, string company, string path) { return Add(Kind.Run, id, name, company, path, "-"); }
        public Target Service(string id, string name, string company, string path, int start, bool running, int mb, bool delayed = false) { var t = Add(Kind.Service, id, name, company, path, start + (delayed ? ":1" : ":0")); t.Running = running; t.Memory = (long)mb << 20; return t; }
        public Target Get(Kind k, string id) { return Things.FirstOrDefault(t => t.Kind == k && string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)); }

        public List<Target> Scan() { return Things.Select(t => new Target { Kind = t.Kind, Id = t.Id, Name = t.Name, Company = t.Company, Path = t.Path, About = t.About, File = t.File, Missing = t.Missing, State = t.State, Running = t.Running, Memory = t.Running ? t.Memory : 0, Policy = t.Policy, Note = t.Note, Off = t.Off }).ToList(); }
        public string Read(Kind k, string id) { var t = Get(k, id); return t == null ? null : t.State; }
        public void Write(Kind k, string id, string s)
        {
            Steps.Add("write " + id); Wait(Pause); if (Refuse.Contains(id)) throw new InvalidOperationException("Windows does not allow changing it.");
            if (!Ignore.Contains(id)) Get(k, id).State = s;
        }
        public bool IsRunning(string s) { var t = Get(Kind.Service, s); return t != null && t.Running; }
        public bool Stop(string s) { Steps.Add("stop " + s); Wait(Pause); if (Stuck.Contains(s)) return false; var t = Get(Kind.Service, s); if (t.Running) _used -= t.Memory; t.Running = false; return true; }
        public bool Start(string s) { Steps.Add("start " + s); var t = Get(Kind.Service, s); if (!t.Running) _used += t.Memory; t.Running = true; return true; }
        public List<string> NeededBy(string s) { List<string> l; return Needs.TryGetValue(s, out l) ? l : new List<string>(); }
        public int CloseTray(Regex r) { Steps.Add("tray " + r); return 1; }
        public bool Online() { return NetworkService == null || IsRunning(NetworkService); }
        public void Wait(int ms) { if (Pause > 0 && ms > 0) System.Threading.Thread.Sleep(Math.Min(ms, 200)); }
        public Dictionary<string, Change> LoadChanges() { return new Dictionary<string, Change>(Saved, StringComparer.OrdinalIgnoreCase); }
        public void SaveChange(Change c) { Steps.Add("save " + c.Id); Saved[c.Key] = c; }
        public void DropChange(Change c) { Saved.Remove(c.Key); }
        public void Memory(out long used, out long total) { used = _used; total = 64L << 30; }
    }

    /// <summary>Walks through the page like a person and checks what it shows. "picture" is called at the points worth seeing.</summary>
    static class Walk
    {
        static readonly System.Reflection.MethodInfo Press = typeof(ButtonBase).GetMethod("OnClick", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        static void Click(ButtonBase b) { Press.Invoke(b, null); } // the same path as a real click
        static IEnumerable<T> All<T>(DependencyObject o) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); if (c is T) yield return (T)c; foreach (var x in All<T>(c)) yield return x; }
        }

        public static async Task Run(TrimPanel panel, FakeSystem sys, Action<string, bool> check, Func<string, Task> picture)
        {
            var w = panel.View; Func<string, FrameworkElement> E = n => (FrameworkElement)w.FindName(n); Func<string, ListBox> L = n => (ListBox)w.FindName(n); Func<string, TextBlock> X = n => (TextBlock)w.FindName(n); Func<string, ButtonBase> B = n => (ButtonBase)w.FindName(n);
            Action<string, bool> Check = (n, ok) => check("optimize: " + n, ok);
            Func<string, string, string, ButtonBase> row = (list, title, tag) => { var l = L(list); foreach (Line x in l.Items) if (x.Title == title) { l.ScrollIntoView(x); l.UpdateLayout(); } return All<ButtonBase>(l).FirstOrDefault(x => !(x is RepeatButton) && x.DataContext is Line && ((Line)x.DataContext).Title == title && (tag == null || tag.Equals(x.Tag))); };
            Func<string, string, CheckBox> sw = (list, title) => (CheckBox)row(list, title, null); Func<bool> asking = () => E("Ask").Visibility == Visibility.Visible;
            Func<string, Task> go = async n => { Click(B("Nav" + n)); await Task.Delay(350); };
            var original = sys.Things.ToDictionary(t => t.Key, t => t.State + t.Running);

            for (int i = 0; i < 100 && X("Headline").Text == "Checking…"; i++) await Task.Delay(100);
            Check("plan has 5 lines: " + ((Panel)E("Plan")).Children.Count, ((Panel)E("Plan")).Children.Count == 5); Check("and the optional ones below: " + L("MoreList").Items.Count, L("MoreList").Items.Count >= 2); await picture("Quick");
            await go("Startup"); Check("only the search of its own tab", E("FindStartupHost").IsVisible && !E("Refresh").IsVisible && !E("UndoAll").IsVisible); await picture("Startup");
            Check("the audio software is one line", L("StartupList").Items.Cast<Line>().Count(l => l.Title.Contains("Audio SW") || l.Title.Contains("Intelligo")) == 1);
            Check("every line says what it does and what happens without it", L("StartupList").Items.Cast<Line>().All(l => l.Parts[0].Note.Length > 10 && l.Parts[0].Off.Length > 5 && l.Tag != "" && !l.Story.Contains("..")));
            Check("Killer is one line", L("StartupList").Items.Cast<Line>().Count(l => l.Title.Contains("Killer")) == 1); Check("no Windows options among the apps", L("StartupList").Items.Cast<Line>().All(l => l.Parts[0].Kind != Kind.Setting));
            Click(sw("StartupList", "Intelligo Audio")); await Task.Delay(300); Check("asks before the audio software", asking()); await picture("Ask");
            Click(B("AskNo")); await Task.Delay(300); Check("cancel leaves the switch on", sw("StartupList", "Intelligo Audio").IsChecked == true);
            Click(sw("StartupList", "Steam")); await Task.Delay(500); Check("Steam is off", sw("StartupList", "Steam").IsChecked == false && !asking());
            Click(sw("StartupList", "Steam")); await Task.Delay(500); Check("Steam is on again and leaves no change", sw("StartupList", "Steam").IsChecked == true && L("ChangeList").Items.Count == 0);

            await go("Services"); await picture("Services");
            Click(row("ServiceList", "Print Spooler", "3")); await Task.Delay(500); Check("Spooler is manual", ((RadioButton)row("ServiceList", "Print Spooler", "3")).IsChecked == true && L("ChangeList").Items.Count == 1);
            foreach (RadioButton b in ((Panel)E("Filters")).Children) if ((string)b.Tag == "All") Click(b);
            Check("all services: " + L("ServiceList").Items.Count, L("ServiceList").Items.Count == 18);
            Click(row("ServiceList", "SysMain", "4")); await Task.Delay(300); Check("asks before SysMain", asking()); Click(B("AskNo")); await Task.Delay(300); Check("SysMain stays automatic", ((RadioButton)row("ServiceList", "SysMain", "2")).IsChecked == true);

            await go("Windows"); Check("every Windows option: " + L("WindowsList").Items.Count, L("WindowsList").Items.Count == Tweaks.All.Length); await picture("Windows");
            Click(sw("WindowsList", "Widgets and News")); await Task.Delay(500); Check("an option turns off without asking", sw("WindowsList", "Widgets and News").IsChecked == false && sys.Read(Kind.Setting, "Widgets") == "0|" && L("ChangeList").Items.Count == 2);
            Click(sw("WindowsList", "Widgets and News")); await Task.Delay(500); Check("and back to exactly what it was", sys.Read(Kind.Setting, "Widgets") == "1|-" && L("ChangeList").Items.Count == 1); Click(sw("WindowsList", "Widgets and News")); await Task.Delay(500);

            await go("Quick"); Click(B("Go")); for (int i = 0; i < 150 && !X("Headline").Text.StartsWith("Done"); i++) await Task.Delay(100);
            Check("done: " + X("Headline").Text + " " + X("Subline").Text, X("Headline").Text == "Done. 5 things turned off."); Check("the optional ones fill the page", E("MoreBox").IsVisible && !E("PlanBox").IsVisible); await picture("Done");
            await go("Startup"); Check("Killer is off", sw("StartupList", "Intel Killer Performance Suite").IsChecked == false);
            await go("Changes"); Check("7 changes: " + L("ChangeList").Items.Count, L("ChangeList").Items.Count == 7); Check("the option is called an option", L("ChangeList").Items.Cast<Line>().Any(l => l.Title == "Widgets and News" && l.Note == "Option: On → Off")); await picture("Changes");
            Click(B("UndoAll")); await Task.Delay(300); Click(B("AskYes")); await Task.Delay(2800); Check("undo all leaves nothing", L("ChangeList").Items.Count == 0 && sys.Saved.Count == 0);
            Check("and the laptop is as it was", sys.Things.All(t => t.State + t.Running == original[t.Key])); await go("Quick"); Check("the plan is back", ((Panel)E("Plan")).Children.Count == 5);
        }
    }
}
#endif
