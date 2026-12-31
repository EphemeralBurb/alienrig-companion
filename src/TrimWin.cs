using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace RigTrim
{
    /// <summary>The real computer. Services through the service manager, startup entries the same way Task Manager does it.</summary>
    public sealed class WindowsSystem : ISystem
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", Run32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
        const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
        const string StoreKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
        const string PackageKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
        const string ServiceKey = @"SYSTEM\CurrentControlSet\Services\";
        const string Mine = @"SOFTWARE\" + Old.Name + @"\Changes"; // only an administrator can write here

        // ---- Scan

        public List<Target> Scan()
        {
            var all = new List<Target>();
            Part(all, Entries); Part(all, Folders); Part(all, StoreApps); Part(all, Tasks); Part(all, ListServices); Part(all, Tweaks.List);
            return all;
        }

        /// <summary>A part that cannot be read does not hide the others.</summary>
        static void Part(List<Target> all, Action<List<Target>> read)
        {
            var some = new List<Target>();
            try { read(some); } catch (Exception e) { Log.Write("scan " + read.Method.Name + ": " + e); }
            all.AddRange(some);
        }

        static RegistryKey Hive(string id) { return id.StartsWith("HKLM") ? Registry.LocalMachine : Registry.CurrentUser; }

        void Entries(List<Target> all)
        {
            foreach (var place in new[] { new[] { "HKCU", RunKey, "Run" }, new[] { "HKLM", RunKey, "Run" }, new[] { "HKLM", Run32, "Run32" } })
                using (var k = Hive(place[0]).OpenSubKey(place[1]))
                {
                    if (k == null) continue;
                    foreach (string name in k.GetValueNames())
                    {
                        string command = Convert.ToString(k.GetValue(name)); if (name == "" || command == "") continue;
                        string id = place[0] + "\\" + place[2] + "\\" + name;
                        var t = new Target { Kind = Kind.Run, Id = id, Name = name, Path = command, State = Read(Kind.Run, id) };
                        Describe(t, Exe(command)); Explain.Locate(t, Exe(command), command); all.Add(t);
                    }
                }
        }

        void Folders(List<Target> all)
        {
            foreach (var place in new[] { new { Hive = "HKCU", Dir = Environment.GetFolderPath(Environment.SpecialFolder.Startup) }, new { Hive = "HKLM", Dir = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup) } })
            {
                if (place.Dir == "" || !Directory.Exists(place.Dir)) continue;
                foreach (string f in Directory.GetFiles(place.Dir))
                {
                    if (System.IO.Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    string id = place.Hive + "\\StartupFolder\\" + System.IO.Path.GetFileName(f);
                    string to = f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? LinkTarget(f) : f;
                    var t = new Target { Kind = Kind.Folder, Id = id, Name = System.IO.Path.GetFileNameWithoutExtension(f), Path = to, State = Read(Kind.Folder, id) };
                    Describe(t, to, false); Explain.Locate(t, to, to); all.Add(t);
                }
            }
        }

        static string LinkTarget(string lnk)
        {
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("72C24DD5-D70A-438B-8A42-98424B88AFB8")));
                string to = shell.CreateShortcut(lnk).TargetPath;
                return string.IsNullOrEmpty(to) ? lnk : to;
            }
            catch (Exception) { return lnk; }
        }

        void StoreApps(List<Target> all)
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var dirs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var k = Registry.CurrentUser.OpenSubKey(PackageKey))
                if (k != null) foreach (string full in k.GetSubKeyNames())
                {
                    var p = full.Split('_'); if (p.Length != 5 || p[3] != "" && p[3] != "neutral") continue; // skips language and scale packages
                    using (var x = k.OpenSubKey(full))
                    {
                        string family = p[0] + "_" + p[p.Length - 1];
                        names[family] = Resource(Convert.ToString(x.GetValue("DisplayName"))); dirs[family] = Convert.ToString(x.GetValue("PackageRootFolder"));
                    }
                }
            using (var k = Registry.CurrentUser.OpenSubKey(StoreKey))
            {
                if (k == null) return;
                foreach (string family in k.GetSubKeyNames())
                {
                    if (names.Count > 0 && !names.ContainsKey(family)) continue; // left behind by an app that is gone
                    using (var app = k.OpenSubKey(family))
                        foreach (string task in app.GetSubKeyNames())
                        {
                            string id = family + "\\" + task, state = Read(Kind.Store, id); if (state == null) continue;
                            string name, dir; if (!names.TryGetValue(family, out name) || string.IsNullOrEmpty(name)) name = family.Split('_')[0].Split('.').Last();
                            dirs.TryGetValue(family, out dir);
                            all.Add(new Target { Kind = Kind.Store, Id = id, Name = name, Path = dir ?? "", Company = "Microsoft Store App", State = state, Policy = state == "3" || state == "4" });
                        }
                }
            }
        }

        static string Resource(string s)
        {
            if (!s.StartsWith("@")) return s; if (!s.StartsWith("@{")) return ""; // only from the app's own package, never from a file somewhere else
            var b = new StringBuilder(512);
            try { return SHLoadIndirectString(s, b, b.Capacity, IntPtr.Zero) == 0 ? b.ToString() : ""; } catch (Exception) { return ""; }
        }

        static dynamic Scheduler() { dynamic s = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("0F87369F-A4E5-4CFC-BD3E-73E6154572DD"), true)); s.Connect(); return s; }

        /// <summary>The tasks of this app. They have their own switches, so they are not in the list.</summary>
        static readonly HashSet<string> Own = new HashSet<string>(new[] { M15Control.AppInfo.Name, Keeper.Task, Keeper.OldTask }.Concat(M15Control.AutoStart.Olds).Select(x => "\\" + x), StringComparer.OrdinalIgnoreCase);

        void Tasks(List<Target> all) { Tasks(Scheduler().GetFolder("\\"), all); }
        void Tasks(dynamic folder, List<Target> all)
        {
            foreach (dynamic t in folder.GetTasks(1))
            {
                try
                {
                    bool starts = false; foreach (dynamic x in t.Definition.Triggers) { int type = (int)x.Type; if (type == 8 || type == 9) starts = true; } // 8 = with Windows, 9 = at sign-in
                    string path = t.Path; if (!starts || Own.Contains(path)) continue;
                    string exe = "", args = ""; foreach (dynamic a in t.Definition.Actions) if ((int)a.Type == 0) { exe = Environment.ExpandEnvironmentVariables(((string)a.Path ?? "").Trim('"')); args = (string)a.Arguments ?? ""; break; }
                    var n = new Target { Kind = Kind.Task, Id = path, Name = path.Substring(path.LastIndexOf('\\') + 1), Path = exe + " " + args, State = t.Enabled ? "1" : "0" };
                    Describe(n, exe); Explain.Locate(n, exe, exe + " " + args);
                    try { n.About = ((string)t.Definition.RegistrationInfo.Description ?? "").Trim(); if (n.About.StartsWith("$(@")) n.About = ""; } catch (Exception) { }
                    n.Name = Regex.Replace(n.Name, @"[-_ ]*(\{[0-9A-Fa-f-]+\}|S-1-5-[\d-]+)$", ""); all.Add(n);
                }
                catch (Exception e) { Log.Write("task: " + e.Message); }
            }
            foreach (dynamic f in folder.GetFolders(0)) { string p = f.Path; if (!p.Equals("\\Microsoft", StringComparison.OrdinalIgnoreCase)) Tasks(f, all); }
        }

        /// <summary>The program inside a command line, with or without quotes.</summary>
        public static string Exe(string command)
        {
            string c = Environment.ExpandEnvironmentVariables(command).Trim();
            if (c.StartsWith("\"")) { int e = c.IndexOf('"', 1); return e > 0 ? c.Substring(1, e - 1) : c.Trim('"'); }
            if (M15Control.Guard.Here(c)) for (int i = c.IndexOf(' '); i > 0; i = c.IndexOf(' ', i + 1)) { string p = c.Substring(0, i); if (File.Exists(p)) return p; if (File.Exists(p + ".exe")) return p + ".exe"; }
            var m = Regex.Match(c, @"^.*?\.(exe|cmd|bat|com|vbs)\b", RegexOptions.IgnoreCase);
            return m.Success ? m.Value : c;
        }

        static void Describe(Target t, string file, bool rename = true)
        {
            try
            {
                if (!M15Control.Guard.Here(file) || !File.Exists(file)) return;
                var v = FileVersionInfo.GetVersionInfo(file); t.Company = (v.CompanyName ?? "").Trim();
                string d = (v.FileDescription ?? "").Trim();
                if (rename && d.Length > 2 && d.Length < 60 && !d.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !Explain.Hosts.IsMatch(System.IO.Path.GetFileName(file))) t.Name = d;
            }
            catch (Exception) { } // a file that cannot be read still shows with its plain name
        }

        // ---- Services

        void ListServices(List<Target> all)
        {
            IntPtr m = OpenSCManager(null, null, 0x0004 | 0x0001); if (m == IntPtr.Zero) throw new Win32Exception();
            try
            {
                int need, count, resume = 0;
                EnumServicesStatusEx(m, 0, 0x30, 3, IntPtr.Zero, 0, out need, out count, ref resume, null); // 0x30: programs only, never drivers
                IntPtr b = Marshal.AllocHGlobal(need + 65536);
                try
                {
                    resume = 0; if (!EnumServicesStatusEx(m, 0, 0x30, 3, b, need + 65536, out need, out count, ref resume, null)) throw new Win32Exception();
                    int size = Marshal.SizeOf(typeof(ENUM));
                    var pids = new Dictionary<int, int>();
                    for (int i = 0; i < count; i++)
                    {
                        var e = (ENUM)Marshal.PtrToStructure(IntPtr.Add(b, i * size), typeof(ENUM));
                        if ((e.Status.Type & 0xC0) != 0) continue; // one copy per user, made by Windows
                        string name = Marshal.PtrToStringUni(e.Name), state = Read(Kind.Service, name); if (state == null || States.Start(state) < 2) continue;
                        var t = new Target { Kind = Kind.Service, Id = name, Name = Marshal.PtrToStringUni(e.Display) ?? "", State = state, Running = e.Status.State != 1, Pid = e.Status.Pid }; if (t.Name == "") t.Name = name; // a service can come without a display name
                        About(t); all.Add(t);
                        if (t.Pid != 0) { int n; pids.TryGetValue(t.Pid, out n); pids[t.Pid] = n + 1; }
                    }
                    foreach (var t in all) if (t.Pid != 0 && pids[t.Pid] == 1) try { using (var p = Process.GetProcessById(t.Pid)) t.Memory = p.WorkingSet64; } catch (Exception) { }
                }
                finally { Marshal.FreeHGlobal(b); }
            }
            finally { CloseServiceHandle(m); }
        }

        static void About(Target t)
        {
            using (var k = Registry.LocalMachine.OpenSubKey(ServiceKey + t.Id))
            {
                if (k == null) return;
                string image = Convert.ToString(k.GetValue("ImagePath")), dll = "";
                if (image.StartsWith(@"\??\")) image = image.Substring(4);
                if (image.StartsWith(@"\SystemRoot", StringComparison.OrdinalIgnoreCase)) image = "%SystemRoot%" + image.Substring(11);
                if (image.IndexOf("svchost", StringComparison.OrdinalIgnoreCase) >= 0) using (var p = k.OpenSubKey("Parameters")) dll = Convert.ToString((p == null ? null : p.GetValue("ServiceDll")) ?? k.GetValue("ServiceDll"));
                string file = dll != "" ? Environment.ExpandEnvironmentVariables(dll) : Exe(image);
                t.Path = dll != "" ? dll : image; Describe(t, file, false);
                if (t.Company == "" && image.IndexOf("svchost", StringComparison.OrdinalIgnoreCase) >= 0) t.Company = "Microsoft Corporation";
                t.Policy = Convert.ToInt32(k.GetValue("LaunchProtected") ?? 0) != 0;
                string d = Convert.ToString(k.GetValue("Description")); t.About = (d.StartsWith("@") ? Resource(d) : d).Trim();
            }
        }

        delegate T Use<T>(IntPtr service);
        static T With<T>(string name, uint access, Use<T> use)
        {
            IntPtr m = OpenSCManager(null, null, 1); if (m == IntPtr.Zero) throw new Win32Exception();
            try
            {
                IntPtr s = OpenService(m, name, access); if (s == IntPtr.Zero) throw Error();
                try { return use(s); } finally { CloseServiceHandle(s); }
            }
            finally { CloseServiceHandle(m); }
        }

        static Exception Error()
        {
            int e = Marshal.GetLastWin32Error();
            return e == 5 ? new InvalidOperationException("Windows does not allow changing it.") : (Exception)new Win32Exception(e);
        }

        static STATUS Status(string name) { return With(name, 4, s => { STATUS st; int n; if (!QueryServiceStatusEx(s, 0, out st, Marshal.SizeOf(typeof(STATUS)), out n)) throw Error(); return st; }); }
        public bool IsRunning(string name) { try { return Status(name).State != 1; } catch (Exception) { return false; } }

        public bool Stop(string name)
        {
            try { With(name, 0x20, s => { STATUS0 st; if (!ControlService(s, 1, out st) && Marshal.GetLastWin32Error() != 1062) throw Error(); return true; }); }
            catch (Exception e) { Log.Write("stop " + name + ": " + e.Message); return !IsRunning(name); }
            for (int i = 0; i < 60; i++) { if (!IsRunning(name)) return true; Thread.Sleep(200); }
            return false;
        }

        public bool Start(string name)
        {
            With(name, 0x10, s => { if (!StartService(s, 0, IntPtr.Zero) && Marshal.GetLastWin32Error() != 1056) throw Error(); return true; });
            return true;
        }

        public List<string> NeededBy(string name)
        {
            try
            {
                return With(name, 8, s =>
                {
                    int need, count; var r = new List<string>();
                    if (EnumDependentServices(s, 3, IntPtr.Zero, 0, out need, out count) || need == 0) return r;
                    IntPtr b = Marshal.AllocHGlobal(need);
                    try
                    {
                        if (!EnumDependentServices(s, 3, b, need, out need, out count)) throw Error();
                        int size = Marshal.SizeOf(typeof(ENUM0));
                        for (int i = 0; i < count; i++) r.Add(Marshal.PtrToStringUni(((ENUM0)Marshal.PtrToStructure(IntPtr.Add(b, i * size), typeof(ENUM0))).Name));
                        return r;
                    }
                    finally { Marshal.FreeHGlobal(b); }
                });
            }
            catch (Exception e) { Log.Write("needed by " + name + ": " + e.Message); return new List<string>(); }
        }

        // ---- Read and write one thing

        static void Split(string id, out string hive, out string list, out string name) { var p = id.Split(new[] { '\\' }, 3); hive = p[0]; list = p[1]; name = p[2]; }

        public string Read(Kind kind, string id)
        {
            string hive, list, name;
            switch (kind)
            {
                case Kind.Service:
                    using (var k = Registry.LocalMachine.OpenSubKey(ServiceKey + id))
                    {
                        object s = k == null ? null : k.GetValue("Start"); if (s == null) return null;
                        int start = Convert.ToInt32(s); return start + ":" + (start == 2 && Convert.ToInt32(k.GetValue("DelayedAutostart") ?? 0) != 0 ? 1 : 0);
                    }
                case Kind.Setting: return Tweaks.Read(id);
                case Kind.Store:
                    using (var k = Registry.CurrentUser.OpenSubKey(StoreKey + "\\" + id)) { object s = k == null ? null : k.GetValue("State"); return s is int ? s.ToString() : null; }
                case Kind.Task:
                    try { return Scheduler().GetFolder("\\").GetTask(id).Enabled ? "1" : "0"; } catch (FileNotFoundException) { return null; } catch (DirectoryNotFoundException) { return null; }
                case Kind.Run:
                    Split(id, out hive, out list, out name);
                    using (var k = Hive(hive).OpenSubKey(list == "Run32" ? Run32 : RunKey)) if (k == null || k.GetValue(name) == null) return null;
                    break;
                default:
                    Split(id, out hive, out list, out name);
                    if (!File.Exists(System.IO.Path.Combine(Environment.GetFolderPath(hive == "HKLM" ? Environment.SpecialFolder.CommonStartup : Environment.SpecialFolder.Startup), name))) return null;
                    break;
            }
            using (var k = Hive(hive).OpenSubKey(Approved + list))
            {
                var b = k == null ? null : k.GetValue(name) as byte[];
                return b == null || b.Length == 0 ? "-" : BitConverter.ToString(b).Replace("-", "");
            }
        }

        public void Write(Kind kind, string id, string state)
        {
            switch (kind)
            {
                case Kind.Service:
                    uint start = (uint)States.Start(state);
                    With(id, 2 | 1, s =>
                    {
                        if (!ChangeServiceConfig(s, 0xFFFFFFFF, start, 0xFFFFFFFF, null, null, IntPtr.Zero, null, null, null, null)) throw Error();
                        if (start == 2 && Read(Kind.Service, id) != state) { int delayed = state.EndsWith(":1") ? 1 : 0; if (!ChangeServiceConfig2(s, 3, ref delayed)) throw Error(); }
                        return true;
                    });
                    return;
                case Kind.Setting: Tweaks.Write(id, state); return;
                case Kind.Store:
                    using (var k = Registry.CurrentUser.OpenSubKey(StoreKey + "\\" + id, true)) k.SetValue("State", int.Parse(state), RegistryValueKind.DWord);
                    return;
                case Kind.Task: Scheduler().GetFolder("\\").GetTask(id).Enabled = state == "1"; return;
            }
            string hive, list, name; Split(id, out hive, out list, out name);
            using (var k = Hive(hive).CreateSubKey(Approved + list))
                if (state == "-") k.DeleteValue(name, false);
                else k.SetValue(name, Enumerable.Range(0, state.Length / 2).Select(i => Convert.ToByte(state.Substring(i * 2, 2), 16)).ToArray(), RegistryValueKind.Binary);
        }

        // ---- The rest

        public int CloseTray(Regex match)
        {
            int n = 0;
            foreach (var p in Process.GetProcesses())
                using (p)
                    try { if (match.IsMatch(p.ProcessName) && p.MainWindowHandle == IntPtr.Zero) { p.Kill(); n++; } }
                    catch (Exception e) { Log.Write("close: " + e.Message); }
            return n;
        }

        public bool Online()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces().Any(a => a.OperationalStatus == OperationalStatus.Up && a.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    a.GetIPProperties().GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any)));
            }
            catch (NetworkInformationException) { return false; }
        }

        public void Wait(int ms) { Thread.Sleep(ms); }

        public Dictionary<string, Change> LoadChanges()
        {
            var r = new Dictionary<string, Change>(StringComparer.OrdinalIgnoreCase);
            using (var all = Registry.LocalMachine.OpenSubKey(Mine))
                if (all != null) foreach (string name in all.GetSubKeyNames())
                    using (var k = all.OpenSubKey(name))
                        try
                        {
                            var c = new Change { Kind = (Kind)Enum.Parse(typeof(Kind), (string)k.GetValue("Kind")), Id = (string)k.GetValue("Id"), Name = (string)k.GetValue("Name"), Before = (string)k.GetValue("Before"), After = (string)k.GetValue("After"),
                                Group = (string)k.GetValue("Group") ?? "", WasRunning = (int)k.GetValue("WasRunning") != 0, When = new DateTime((long)k.GetValue("When"), DateTimeKind.Utc) };
                            States.On(c.Kind, c.Before); States.On(c.Kind, c.After); r[c.Key] = c;
                        }
                        catch (Exception e) { Log.Write("change " + name + ": " + e.Message); }
            return r;
        }

        static string Slot(Change c) { using (var h = System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(c.Key.ToLowerInvariant())), 0, 12).Replace("-", ""); }

        public void SaveChange(Change c)
        {
            using (var k = Registry.LocalMachine.CreateSubKey(Mine + "\\" + Slot(c)))
            {
                k.SetValue("Kind", c.Kind.ToString()); k.SetValue("Id", c.Id); k.SetValue("Name", c.Name); k.SetValue("Before", c.Before); k.SetValue("After", c.After); k.SetValue("Group", c.Group);
                k.SetValue("WasRunning", c.WasRunning ? 1 : 0, RegistryValueKind.DWord); k.SetValue("When", c.When.Ticks, RegistryValueKind.QWord);
            }
        }

        public void DropChange(Change c) { using (var k = Registry.LocalMachine.OpenSubKey(Mine, true)) if (k != null) k.DeleteSubKeyTree(Slot(c), false); }

        public void Memory(out long used, out long total)
        {
            var m = new MEMORY { Length = Marshal.SizeOf(typeof(MEMORY)) }; GlobalMemoryStatusEx(ref m); total = (long)m.Total; used = (long)(m.Total - m.Free);
        }

        [StructLayout(LayoutKind.Sequential)] struct STATUS0 { public int Type, State, Accepts, Exit, Specific, Check, Hint; }
        [StructLayout(LayoutKind.Sequential)] struct STATUS { public int Type, State, Accepts, Exit, Specific, Check, Hint, Pid, Flags; }
        [StructLayout(LayoutKind.Sequential)] struct ENUM { public IntPtr Name, Display; public STATUS Status; }
        [StructLayout(LayoutKind.Sequential)] struct ENUM0 { public IntPtr Name, Display; public STATUS0 Status; }
        [StructLayout(LayoutKind.Sequential)] struct MEMORY { public int Length, Load; public ulong Total, Free, PageTotal, PageFree, VirtualTotal, VirtualFree, Extended; }
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenSCManager(string machine, string db, uint access);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenService(IntPtr m, string name, uint access);
        [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr h);
        [DllImport("advapi32.dll", EntryPoint = "EnumServicesStatusExW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool EnumServicesStatusEx(IntPtr m, int level, int type, int state, IntPtr b, int size, out int need, out int count, ref int resume, string group);
        [DllImport("advapi32.dll", EntryPoint = "EnumDependentServicesW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool EnumDependentServices(IntPtr s, int state, IntPtr b, int size, out int need, out int count);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool QueryServiceStatusEx(IntPtr s, int level, out STATUS st, int size, out int need);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool ControlService(IntPtr s, int control, out STATUS0 st);
        [DllImport("advapi32.dll", EntryPoint = "StartServiceW", SetLastError = true)] static extern bool StartService(IntPtr s, int n, IntPtr args);
        [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool ChangeServiceConfig(IntPtr s, uint type, uint start, uint error, string path, string group, IntPtr tag, string deps, string user, string pass, string display);
        [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", SetLastError = true)] static extern bool ChangeServiceConfig2(IntPtr s, int level, ref int info);
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORY m);
        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int SHLoadIndirectString(string s, StringBuilder b, int size, IntPtr reserved);
    }

    public static class Log
    {
        static readonly object Gate = new object();
        public static string File_ { get { return Path.Combine(M15Control.Settings.Folder, "log.txt"); } }
        public static void Write(string text)
        {
            lock (Gate) try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(File_));
                if (File.Exists(File_) && new FileInfo(File_).Length > 200000) File.Delete(File_);
                File.AppendAllText(File_, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + "optimize: " + text + "\r\n");
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// "Keep It Off": a task at sign-in that checks once and closes. It runs the same copy in Program Files as Start With Windows,
    /// where other programs cannot swap it.
    /// </summary>
    public static class Keeper
    {
        public const string Task = "AlienRig Keep Off", OldTask = Old.Name + " Keep Off";
        static string Programs { get { return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); } }
        static string Exe { get { return Path.Combine(Programs, M15Control.AppInfo.Name, M15Control.AppInfo.Name + ".exe"); } }
        static string Me { get { return System.Reflection.Assembly.GetExecutingAssembly().Location; } }

        static bool Has(string task) { string o; return M15Control.AutoStart.Run("/Query /TN \"" + task + "\"", out o) == 0; }
        public static bool Exists() { return Has(Task); }

        /// <summary>A newer version replaces the copy that the task runs. The task of RigTrim becomes this one; it goes away only once the new one is there.</summary>
        public static void Update()
        {
            string o;
            if (Has(OldTask))
            {
                string bad = Set(true); if (bad != null) { Log.Write("keep it off: " + bad); return; }
                M15Control.AutoStart.Run("/Delete /F /TN \"" + OldTask + "\"", out o); Log.Write("keep it off: moved from RigTrim");
            }
            else if (Exists() && !string.Equals(Exe, Me, StringComparison.OrdinalIgnoreCase)) try { File.Copy(Me, Exe, true); } catch (Exception e) { Log.Write("keep it off: " + e.Message); }
            string was = Path.Combine(Programs, Old.Name);
            if (!Directory.Exists(was) || Has(OldTask)) return;
            try { File.Delete(Path.Combine(was, Old.Name + ".exe")); Directory.Delete(was); } catch (IOException) { } catch (UnauthorizedAccessException) { } // only its copy, and the folder if nothing else is in it
        }

        /// <summary>null = done.</summary>
        public static string Set(bool on)
        {
            string o;
            if (!on) return M15Control.AutoStart.Run("/Delete /F /TN \"" + Task + "\"", out o) == 0 ? null : "It could not be turned off: " + o;
            string bad = M15Control.AutoStart.Create(Task, "--keep", "PT1M", "PT10M"); return bad == null ? null : "It could not be turned on: " + bad;
        }
    }
}
