#if DEMO
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace RigTrim
{
    static class Tests
    {
        static int _bad, _n; static readonly List<string> Out = new List<string>();
        static void Is(string what, bool ok) { _n++; if (!ok) _bad++; Out.Add((ok ? "ok   " : "FAIL ") + what); }
        static int End(string file) { Out.Add(_bad == 0 ? "ALL OK (" + _n + ")" : _bad + " of " + _n + " FAILED"); File.WriteAllLines(file ?? "tests.txt", Out); return _bad; }
        static Target T(IEnumerable<Target> all, string id) { return all.First(t => t.Id == id); }

        public static int Run(string file)
        {
            try { Engine(); Judging(); Words(); Text(); Options(); } catch (Exception e) { Is(e.ToString(), false); }
            return End(file);
        }

        static void Engine()
        {
            var sys = new FakeSystem { Pause = 0 }; var original = sys.Things.ToDictionary(t => t.Key, t => t.State + t.Running);
            var e = new Engine(sys); var all = e.Scan(); var plan = Groups.Plan(all);
            Is("plan: " + string.Join(", ", plan.Select(g => g[0].Family ?? g[0].Name)), plan.Count == 5);
            Is("Killer has 4 parts", plan.First(g => g[0].Family == "Intel Killer Performance Suite").Count == 4);
            Is("Intel DSA has 3 parts", plan.First(g => g[0].Family == "Intel Driver & Support Assistant").Count == 3);
            Is("a stopped manual service is not in the plan", !plan.SelectMany(g => g).Any(t => t.Id == "Fax"));
            var batch = plan.SelectMany(g => g).ToList(); sys.Steps.Clear(); var r = e.TurnOff(batch);
            Is("all done", r.Done == batch.Count && r.Failed.Count == 0); Is("6 services stopped: " + r.Stopped, r.Stopped == 6);
            Is("each original is stored before its change", batch.All(t => sys.Steps.IndexOf("save " + t.Id) >= 0 && sys.Steps.IndexOf("save " + t.Id) < sys.Steps.IndexOf("write " + t.Id)));
            Is("stops come after every change", sys.Steps.FindIndex(x => x.StartsWith("stop")) > sys.Steps.FindLastIndex(x => x.StartsWith("write")));
            Is("nothing left in the plan", Groups.Plan(e.Scan()).Count == 0);
            Is("untouched things did not change", sys.Things.Where(t => !batch.Any(b => b.Key == t.Key)).All(t => t.State + t.Running == original[t.Key]));
            var again = new Engine(sys); Is("the changes survive a restart", again.Changes.Count == batch.Count);
            Is("the group stays on screen when off", Groups.Startup(again.Scan(), again.Changes).Any(g => g[0].Family == "Intel Killer Performance Suite" && g.Count == 4));

            sys.Get(Kind.Service, "Killer Network Service").State = "2:0"; sys.Get(Kind.Service, "Killer Network Service").Running = true; sys.Get(Kind.Run, "HKLM\\Run32\\DSATray").State = "-";
            var k = again.Keep(); Is("keep turns off what an update turned on: " + string.Join(", ", k), k.Count == 2 && !sys.IsRunning("Killer Network Service"));
            Is("keep twice does nothing", again.Keep().Count == 0);
            foreach (var c in again.Changes.Values.ToList()) Is("undo " + c.Name, again.Undo(c) == "");
            Is("undo puts back exactly the original", sys.Things.All(t => t.State + t.Running == original[t.Key])); Is("no changes left", again.Changes.Count == 0 && sys.Saved.Count == 0);

            sys = new FakeSystem { Pause = 0 }; e = new Engine(sys); all = e.Scan(); var d = T(all, "DiagTrack");
            sys.Refuse.Add("DiagTrack"); r = e.TurnOff(new[] { d }); Is("a refusal is reported and leaves no trace", r.Failed.Count == 1 && sys.Saved.Count == 0 && e.Changes.Count == 0 && sys.IsRunning("DiagTrack"));
            sys.Refuse.Clear(); sys.Ignore.Add("DiagTrack"); r = e.TurnOff(new[] { d }); Is("a change that Windows ignores is a failure", r.Failed.Count == 1 && sys.Saved.Count == 0);
            sys.Ignore.Clear(); sys.Stuck.Add("DiagTrack"); r = e.TurnOff(new[] { d }); Is("a service that does not stop asks for a restart", r.Done == 1 && r.NeedsRestart);
            sys.Refuse.Add("DiagTrack"); Is("a failed undo keeps the change", e.Undo(e.Changes.Values.First()) != "" && e.Changes.Count == 1 && sys.Saved.Count == 1);

            sys = new FakeSystem { Pause = 0, NetworkService = "Killer Network Service" }; e = new Engine(sys); all = e.Scan(); r = e.TurnOff(Groups.Plan(all).SelectMany(g => g).ToList());
            Is("if the network goes down, Killer comes back", r.NetworkRestored && sys.IsRunning("Killer Network Service") && sys.Read(Kind.Service, "Killer Network Service") == "2:0");
            Is("and the rest stays off", !sys.IsRunning("DiagTrack") && !sys.IsRunning("DSAService") && !e.Changes.Values.Any(c => c.Group.Contains("Killer")));

            sys = new FakeSystem { Pause = 0 }; sys.Needs["Killer Network Service"] = new List<string> { "SketchLicense" }; e = new Engine(sys); all = e.Scan();
            r = e.TurnOff(new[] { T(all, "Killer Network Service") }); Is("a service that another one needs stays on", r.Failed.Count == 1 && sys.IsRunning("Killer Network Service"));
            sys.Needs["Killer Network Service"] = new List<string> { "KAPSService" }; r = e.TurnOff(all.Where(t => t.Family == "Intel Killer Performance Suite").ToList());
            Is("unless both go off together, the needy one first", r.Failed.Count == 0 && sys.Steps.IndexOf("stop KAPSService") < sys.Steps.IndexOf("stop Killer Network Service"));
            r = e.TurnOff(new[] { T(all, "WlanSvc") }); Is("a locked service is never touched", r.Failed.Count == 1 && sys.IsRunning("WlanSvc"));

            var s = T(all, "Spooler"); Is("to manual", e.Set(s, "3:0") == "" && sys.Read(Kind.Service, "Spooler") == "3:0"); Is("then off", e.TurnOff(new[] { s }).Done == 1);
            Is("the first original is kept", e.Changes[s.Key].Before == "2:0"); Is("and turning on goes back to it", e.TurnOn(s) == "" && sys.Read(Kind.Service, "Spooler") == "2:0" && sys.IsRunning("Spooler") && !e.Changes.ContainsKey(s.Key));
            sys.Things.RemoveAll(t => t.Id == "DSAService"); Is("uninstalled in between", e.TurnOff(new[] { T(all, "DSAService") }).Failed.Count == 1);
        }

        static void Judging()
        {
            Func<Kind, string, string, string, string, Level> judge = (k, id, name, company, path) => { var t = new Target { Kind = k, Id = id, Name = name, Company = company, Path = path, State = States.DefaultOn(k) }; Catalog.Judge(t); return t.Level; };
            foreach (string s in "RpcSs Winmgmt WlanSvc Dhcp Dnscache Audiosrv WinDefend mpssvc BFE wuauserv TextInputManagementService WbioSrvc bthserv PlugPlay Power".Split(' ')) Is(s + " is locked", judge(Kind.Service, s, s, "Microsoft Corporation", "x.dll") == Level.Locked);
            Is("protected by Windows is locked", new Func<bool>(() => { var t = new Target { Kind = Kind.Service, Id = "x", Name = "x", State = "2:0", Policy = true }; Catalog.Judge(t); return t.Level == Level.Locked; })());
            Is("unknown Windows service asks", judge(Kind.Service, "SomethingNew", "Something New", "Microsoft Corporation", "new.dll") == Level.Caution);
            foreach (string s in "SysMain WerSvc DPS RemoteRegistry".Split(' ')) Is(s + " is not suggested", judge(Kind.Service, s, s, "Microsoft Corporation", "x.dll") == Level.Caution);
            Is("graphics driver asks", judge(Kind.Service, "NVDisplay.ContainerLocalSystem", "NVIDIA Display Container LS", "NVIDIA Corporation", "a.exe") == Level.Caution);
            Is("Intel audio is not DSA or Killer", judge(Kind.Service, "IntelAudioService", "Intel(R) Audio Service", "Intel", "a.exe") == Level.Caution);
            Is("Wi-Fi driver service is not Killer", judge(Kind.Service, "WlanWpanSvc", "Intel(R) Wireless Service", "Intel Corporation", "a.exe") == Level.Caution);
            foreach (string s in "Killer Network Service|Killer Provider Data Helper Service|Killer Dynamic Bandwidth Manager|xTendUtilityService|KAPSService".Split('|')) Is(s + " is Killer", judge(Kind.Service, s, s, "Rivet Networks", "a.exe") == Level.Quick);
            Is("browser updates ask", judge(Kind.Service, "edgeupdate", "Microsoft Edge Update Service (edgeupdate)", "Microsoft Corporation", "MicrosoftEdgeUpdate.exe") == Level.Caution && judge(Kind.Task, "\\GoogleUpdaterTaskSystem1", "GoogleUpdaterTaskSystem1", "Google LLC", "updater.exe") == Level.Caution);
            Is("AlienRig asks", judge(Kind.Task, "\\AlienRig Companion", "AlienRig Companion", "", "AlienRig Companion.exe") == Level.Caution);
            Is("unknown program has no opinion", judge(Kind.Run, "HKCU\\Run\\Blender Notes", "Blender Notes", "Someone", "b.exe") == Level.Normal);
            Is("Claude asks", judge(Kind.Store, "Claude_abc\\Startup", "Claude", "Microsoft Store App", "") == Level.Caution);
        }

        static void Words()
        {
            Func<Kind, string, string, string, string, string, Target> look = (k, id, name, company, path, about) => { var t = new Target { Kind = k, Id = id, Name = name, Company = company, Path = path, About = about, State = States.DefaultOn(k) }; Explain.Locate(t, WindowsSystem.Exe(path), path); t.Missing = false; Catalog.Judge(t); return t; };
            var a = look(Kind.Run, "HKLM\\Run\\iGo", "Audio SW Server/API library", "Intelligo Technology Inc.", "C:\\W\\iGoSwServer.exe", ""); Is("Intelligo is audio: " + a.Note, a.Level == Level.Caution && a.Family == "Intelligo Audio" && a.Note.Contains("audio"));
            a = look(Kind.Task, "\\BloatRemoval", "BloatRemoval", "", "powershell.exe -File \"C:\\a b\\x.ps1\"", ""); Is("BloatRemoval: " + a.Note + " / " + a.File, a.Level == Level.Normal && a.Note.Contains("preinstalled") && a.File == "C:\\a b\\x.ps1");
            a = look(Kind.Task, "\\X", "X", "", "powershell.exe -NoProfile -File C:\\s\\y.ps1 -Quiet", ""); Is("script: " + a.Note, a.Note == "Runs the script y.ps1 when you sign in." && a.File == "C:\\s\\y.ps1");
            a = look(Kind.Task, "\\X", "X", "", "cmd.exe /c start thing", ""); Is("command: " + a.Note, a.Note.Contains("cmd.exe"));
            a = look(Kind.Task, "\\X", "X", "", "powershell.exe -enc SQBFAFgAIAAoAE4AZQB3AC0ATwBiAGoA", ""); Is("hidden: " + a.Note, a.Note.Contains("Check it"));
            a = look(Kind.Task, "\\X", "X", "", "powershell.exe -ExecutionPolicy Bypass -WindowStyle Hidden -File C:\\s\\y.ps1", ""); Is("an ordinary script is not called hidden", !a.Note.Contains("Check it"));
            a = look(Kind.Run, "HKCU\\Run\\Foo", "Foo Notes", "Foo Ltd.", "C:\\f\\foo.exe", ""); Is("unknown: " + a.Note, a.Note == "Opens Foo Notes, by Foo Ltd, when you sign in." && a.Off != "" && a.Level == Level.Normal);
            a = look(Kind.Run, "HKCU\\Run\\Foo", "Foo Updater", "Foo Ltd.", "C:\\f\\fu.exe", ""); Is("updater: " + a.Note, a.Level == Level.Optional);
            a = look(Kind.Run, "HKCU\\Run\\Foo", "Foo Sound Panel", "Foo", "C:\\f\\fs.exe", ""); Is("sound: " + a.Note, a.Level == Level.Caution);
            a = look(Kind.Task, "\\X", "X Thing", "", "C:\\f\\x.exe", "Cleans  the logs"); Is("its own description comes first: " + a.Note, a.Note == "Cleans the logs.");
            a = look(Kind.Run, "HKCU\\Run\\Foo", "Foo", "Foo", "C:\\f\\foo.exe", ""); a.Missing = true; Catalog.Judge(a); Is("leftover: " + a.Note, a.Note.Contains("not there"));
            var w = new Target(); Explain.Locate(w, "C:\\Program Files\\WindowsApps\\x\\y.exe", ""); Is("the hidden Store folder is not called missing", !w.Missing); Explain.Locate(w, "Q:\\x\\y.exe", ""); Is("nor a drive that is not there", !w.Missing); Explain.Locate(w, "C:\\no such\\y.exe", ""); Is("a missing file is", w.Missing);

            Func<string, string, string, Target> run = (id, name, path) => new Target { Kind = Kind.Run, Id = id, Name = name, Path = path, File = path, State = "-" };
            var two = new List<Target> { run("HKLM\\Run\\A", "Tool", "C:\\t.exe"), run("HKLM\\Run32\\A", "Tool", "C:\\t.exe") }; Groups.Twins(two); Is("the same command twice is one line", Groups.Of(two).Count == 1 && two[0].Name == "Tool");
            two = new List<Target> { run("HKLM\\Run\\A", "Tool", "C:\\t.exe"), run("HKLM\\Run\\B", "Tool", "C:\\u.exe") }; Groups.Twins(two); Is("two files with one name: " + two[0].Name + ", " + two[1].Name, two[0].Name == "Tool (t.exe)" && two[1].Name == "Tool (u.exe)" && Groups.Of(two).Count == 2);
            two = new List<Target> { run("HKLM\\Run\\A", "Tool", "C:\\t.exe -1"), run("HKLM\\Run\\B", "Tool", "C:\\t.exe -2") }; two[0].File = two[1].File = "C:\\t.exe"; Groups.Twins(two); Is("one file with two commands: " + two[0].Name, two[0].Name == "Tool (A)" && two[1].Name == "Tool (B)");
        }

        static void Options()
        {
            Is("options: names and ids are unique", Tweaks.All.Select(t => t.Id).Distinct().Count() == Tweaks.All.Length && Tweaks.All.Select(t => t.Name).Distinct().Count() == Tweaks.All.Length);
            Is("options: each says what it does, what happens without it and when", Tweaks.All.All(t => t.Note.EndsWith(".") && t.Without.EndsWith(".") && t.When.EndsWith(".") && t.Values.Length > 0 && t.Values.All(v => v.Path.StartsWith("HK") && v.On != v.Off)));
            var sys = new FakeSystem { Pause = 0 }; var e = new Engine(sys); var all = e.Scan(); var w = all.First(t => t.Id == "Edge");
            Is("options: never in the plan or among the apps", !Groups.Plan(all).SelectMany(g => g).Concat(Groups.Startup(all, e.Changes).SelectMany(g => g)).Any(t => t.Kind == Kind.Setting));
            Is("options: off keeps every original value", e.TurnOff(new[] { w }).Done == 1 && sys.Saved[w.Key].Before == "1|-;-" && !w.On);
            sys.Get(Kind.Setting, "Edge").State = "1|-;-"; Is("options: Keep It Off covers them too", new Engine(sys).Keep().SequenceEqual(new[] { w.Name }) && sys.Read(Kind.Setting, "Edge") == "0|");
            Is("options: on goes back to the original", e.TurnOn(w) == "" && sys.Read(Kind.Setting, "Edge") == "1|-;-" && e.Changes.Count == 0);
            Is("options: one that was off before can be turned on", !all.First(t => t.Id == "AdId").On && e.TurnOn(all.First(t => t.Id == "AdId")) == "" && sys.Read(Kind.Setting, "AdId") == "1|");
        }

        static void Text()
        {
            Is("command with quotes", WindowsSystem.Exe("\"C:\\A B\\c.exe\" -x \"y\"") == "C:\\A B\\c.exe"); Is("command without quotes", WindowsSystem.Exe("C:\\A B\\c.exe -x") == "C:\\A B\\c.exe");
            string off = States.Off(Kind.Run, new DateTime(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc)); Is("off is 12 bytes and starts with 03", off.Length == 24 && off.StartsWith("03000000") && !States.On(Kind.Run, off));
            Is("Task Manager states", States.On(Kind.Run, "-") && States.On(Kind.Run, "060000000000000000000000") && !States.On(Kind.Run, "030000000000000000000000") && !States.On(Kind.Run, "070000000000000000000000"));
        }

        /// <summary>The real code on the registry and the service manager of the computer where it runs. Only for a throwaway Windows: it creates and removes test services and entries.</summary>
        public static int RunWindows(string file)
        {
            const string run = @"Software\Microsoft\Windows\CurrentVersion\Run", store = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\RigTrimTest_abc\Startup";
            string link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "RigTrimTest.cmd");
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(run)) k.SetValue("RigTrimTest", "\"C:\\windows\\system32\\notepad.exe\" -x"); using (var k = Registry.LocalMachine.CreateSubKey(run)) k.SetValue("DSATray", "C:\\windows\\system32\\notepad.exe");
                using (var k = Registry.CurrentUser.CreateSubKey(store)) k.SetValue("State", 2); Directory.CreateDirectory(Path.GetDirectoryName(link)); File.WriteAllText(link, "rem");
                var sys = new WindowsSystem(); var e = new Engine(sys); foreach (var c in e.Changes.Values.ToList()) e.Undo(c); var all = e.Scan();
                Is("scan finds " + all.Count + ": " + string.Join(", ", all.GroupBy(t => t.Kind).Select(g => g.Key + " " + g.Count())), all.Count > 5);
                Is("services in a few lines: " + string.Join("; ", all.Where(t => t.Kind == Kind.Service).Take(4).Select(t => t.Id + "/" + t.Name + "/" + t.State + "/" + t.Running + "/" + t.Company)), all.Any(t => t.Kind == Kind.Service));
                Is("no drivers in the list", !all.Any(t => t.Kind == Kind.Service && t.Path.EndsWith(".sys", StringComparison.OrdinalIgnoreCase)));
                foreach (string id in new[] { "HKCU\\Run\\RigTrimTest", "HKLM\\Run\\DSATray", "HKCU\\StartupFolder\\RigTrimTest.cmd", "RigTrimTest_abc\\Startup", "DSAService", "Killer Network Service" })
                {
                    var t = all.FirstOrDefault(x => x.Id == id); Is("found " + id, t != null); if (t == null) continue;
                    string before = sys.Read(t.Kind, t.Id); bool ran = t.Kind == Kind.Service && sys.IsRunning(t.Id);
                    var r = e.TurnOff(new[] { t }); Is("  off " + sys.Read(t.Kind, t.Id) + " " + r.Items[0].Problem, r.Done == 1 && !States.On(t.Kind, sys.Read(t.Kind, t.Id)));
                    if (t.Kind == Kind.Service) Is("  stopped (it was " + (ran ? "running" : "stopped") + ")", !sys.IsRunning(t.Id));
                    var other = new Engine(sys); Change c; Is("  stored", other.Changes.TryGetValue(t.Key, out c) && c.Before == before && c.WasRunning == ran);
                    string p = other.Undo(c); Is("  undo " + before + " " + p, p == "" && sys.Read(t.Kind, t.Id) == before && (t.Kind != Kind.Service || sys.IsRunning(t.Id) == ran)); e = new Engine(sys); Is("  nothing stored", e.Changes.Count == 0);
                }
                foreach (var tw in Tweaks.All)
                {
                    foreach (bool there in new[] { false, true })
                    {
                        foreach (var v in tw.Values) using (var k = (v.Path.StartsWith("HKLM") ? Registry.LocalMachine : Registry.CurrentUser).CreateSubKey(v.Path.Substring(5))) if (there) k.SetValue(v.Name, 7); else k.DeleteValue(v.Name, false);
                        string was = Tweaks.Read(tw.Id); e = new Engine(sys); var t = e.Scan().First(x => x.Kind == Kind.Setting && x.Id == tw.Id); var r = e.TurnOff(new[] { t }); string off = Tweaks.Read(tw.Id); e = new Engine(sys); string p = e.Undo(e.Changes[t.Key]);
                        Is("option " + tw.Id + (there ? " with values" : " without values") + ": " + was + " > " + off + " > " + Tweaks.Read(tw.Id) + " " + p, r.Done == 1 && was.StartsWith("1|") && off.StartsWith("0|") && Tweaks.Read(tw.Id) == was && p == "" && new Engine(sys).Changes.Count == 0);
                        foreach (var v in tw.Values) using (var k = (v.Path.StartsWith("HKLM") ? Registry.LocalMachine : Registry.CurrentUser).CreateSubKey(v.Path.Substring(5))) k.DeleteValue(v.Name, false);
                    }
                }
                all = e.Scan(); var d = T(all, "DSAService"); Is("delayed start is read: " + d.State, d.State == "2:1"); Is("DSA is one group of 3", all.Count(t => t.Family == "Intel Driver & Support Assistant") == 3);
                Out.Add("needed by (Wine always answers none): " + string.Join(",", sys.NeededBy("Killer Network Service")));
                Is("a missing thing reads as null", sys.Read(Kind.Service, "NoSuchThing") == null && sys.Read(Kind.Run, "HKCU\\Run\\No") == null);
                long used, total; sys.Memory(out used, out total); Is("memory " + used + " of " + total, used > 0 && total > used); Out.Add("online: " + sys.Online());
            }
            catch (Exception x) { Is(x.ToString(), false); }
            finally
            {
                using (var k = Registry.CurrentUser.OpenSubKey(run, true)) k.DeleteValue("RigTrimTest", false); using (var k = Registry.LocalMachine.OpenSubKey(run, true)) k.DeleteValue("DSATray", false);
                Registry.CurrentUser.DeleteSubKeyTree(store.Substring(0, store.LastIndexOf('\\')), false); File.Delete(link);
            }
            return End(file);
        }
    }
}
#endif
