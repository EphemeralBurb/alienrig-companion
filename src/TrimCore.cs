using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RigTrim
{
    // The Optimize page. It was a separate app, RigTrim, until AlienRig Companion 0.3.
    public static class Old
    {
        /// <summary>The changes stay where RigTrim wrote them, so that what it turned off can still be undone here. Never rename it.</summary>
        public const string Name = "RigTrim";
    }

    public enum Kind { Run, Folder, Store, Task, Service, Setting }

    /// <summary>Quick = the Optimize button turns it off. Optional = suggested, only by hand. Normal = no opinion.
    /// Caution = asks first. Locked = this app never changes it.</summary>
    public enum Level { Quick, Optional, Normal, Caution, Locked }

    /// <summary>One thing that Windows starts by itself (a startup entry, a Store app, a scheduled task or a service), or one Windows option.</summary>
    public sealed class Target
    {
        public Kind Kind;
        public string Id;            // unique, and enough to find it again
        public string Name, Company = "", Path = "", About = "";
        public string State;         // see States
        public bool Running;         // services only
        public int Pid;
        public long Memory;          // bytes, 0 = unknown or shared with other services
        public bool Policy;          // set by the organization, or protected by Windows
        public Level Level = Level.Normal;
        public string Note = "", Off = "", Family; // what it does, and what happens without it
        public string File = "";     // the program or the script that really runs
        public bool Missing;         // that file is gone
        public Rule Rule;

        public string Key { get { return Kind + "|" + Id; } }
        public bool On { get { return States.On(Kind, State); } }
        /// <summary>Works in the background today: a service on demand that is stopped does not.</summary>
        public bool Active { get { return Kind == Kind.Service ? States.Start(State) == 2 || Running && States.Start(State) != 4 : On; } }
    }

    /// <summary>
    /// Every state is a short text, so that the exact original can be stored and put back.
    /// Run and Folder: "-" (no value) or the bytes of StartupApproved in hex; odd first byte = off, as Task Manager writes it.
    /// Store: 0 off, 1 off by the user, 2 on, 3 off by policy, 4 on by policy. Task: 0 or 1.
    /// Setting: 1 on or 0 off, "|", and every registry value behind it (see Tweaks). Without the values: the usual ones.
    /// Service: start type and delayed flag, "2:1". Start types: 0 boot, 1 system, 2 automatic, 3 manual, 4 disabled.
    /// </summary>
    public static class States
    {
        public static bool On(Kind k, string s)
        {
            switch (k)
            {
                case Kind.Service: return Start(s) != 4;
                case Kind.Store: return s == "2" || s == "4";
                case Kind.Task: return s == "1";
                case Kind.Setting: return s.StartsWith("1");
                default: return s == "-" || s.Length < 2 || Convert.ToInt32(s.Substring(0, 2), 16) % 2 == 0;
            }
        }

        public static int Start(string s) { int i = s.IndexOf(':'); return int.Parse(i < 0 ? s : s.Substring(0, i)); }

        public static string Off(Kind k, DateTime now)
        {
            switch (k)
            {
                case Kind.Service: return "4:0";
                case Kind.Store: return "1";
                case Kind.Task: return "0";
                case Kind.Setting: return "0|";
                default: return "03000000" + BitConverter.ToString(BitConverter.GetBytes(now.ToFileTimeUtc())).Replace("-", "");
            }
        }

        public static string DefaultOn(Kind k)
        {
            switch (k)
            {
                case Kind.Service: return "2:0";
                case Kind.Store: return "2";
                case Kind.Task: return "1";
                case Kind.Setting: return "1|";
                default: return "020000000000000000000000";
            }
        }

        /// <summary>For startup entries only on or off matters; the bytes also hold the time of the change.</summary>
        public static bool Same(Kind k, string a, string b) { return k == Kind.Service ? a == b : On(k, a) == On(k, b); }

        public static string Words(Kind k, string s)
        {
            if (k != Kind.Service) return On(k, s) ? "On" : "Off";
            switch (Start(s)) { case 2: return s.EndsWith(":1") ? "Automatic (Delayed)" : "Automatic"; case 3: return "Manual"; case 4: return "Off"; default: return "Boot"; }
        }
    }

    /// <summary>One change that can be undone. It is stored before anything is touched.</summary>
    public sealed class Change
    {
        public Kind Kind;
        public string Id, Name, Before, After, Group = "";
        public bool WasRunning;
        public DateTime When;
        public string Key { get { return Kind + "|" + Id; } }
    }

    /// <summary>Everything the app needs from Windows. The demo and the tests use a simulated one.</summary>
    public interface ISystem
    {
        List<Target> Scan();
        /// <summary>Null = it does not exist any more.</summary>
        string Read(Kind kind, string id);
        void Write(Kind kind, string id, string state);
        bool IsRunning(string service);
        /// <summary>False = Windows did not stop it in time.</summary>
        bool Stop(string service);
        bool Start(string service);
        /// <summary>Services that need this one, whatever their state.</summary>
        List<string> NeededBy(string service);
        /// <summary>Closes the tray programs that match and have no open window. Returns how many.</summary>
        int CloseTray(Regex processName);
        /// <summary>True if any network adapter has a way out.</summary>
        bool Online();
        void Wait(int ms);
        Dictionary<string, Change> LoadChanges();
        void SaveChange(Change c);
        void DropChange(Change c);
        void Memory(out long used, out long total);
    }

    public sealed class Outcome
    {
        public Target Target; public string Problem = ""; public bool Ok, Stopped, NeedsRestart;
    }

    public sealed class Report
    {
        public List<Outcome> Items = new List<Outcome>();
        public int Closed; public bool NetworkRestored;
        public int Done { get { return Items.Count(i => i.Ok); } }
        public int Stopped { get { return Items.Count(i => i.Stopped); } }
        public bool NeedsRestart { get { return Items.Any(i => i.NeedsRestart); } }
        public List<Outcome> Failed { get { return Items.Where(i => !i.Ok).ToList(); } }
    }

    public sealed class Engine
    {
        readonly ISystem _sys;
        public Dictionary<string, Change> Changes;
        public Engine(ISystem sys) { _sys = sys; Changes = sys.LoadChanges(); }

        public List<Target> Scan()
        {
            var all = _sys.Scan();
            foreach (var t in all) Catalog.Judge(t);
            Groups.Twins(all);
            return all;
        }

        /// <summary>Turns off a batch. Start types change first and the stops come later, so that the services of one program cannot start each other again.</summary>
        public Report TurnOff(IList<Target> targets, Action<Target, int> progress = null)
        {
            var r = new Report(); int n = 0;
            var batch = new HashSet<string>(targets.Where(t => t.Kind == Kind.Service).Select(t => t.Id), StringComparer.OrdinalIgnoreCase);
            bool net = targets.Any(t => t.Rule != null && t.Rule.Network), wasOnline = net && _sys.Online();
            foreach (var t in targets)
            {
                if (progress != null) progress(t, n++);
                var o = new Outcome { Target = t }; r.Items.Add(o);
                if (t.Level == Level.Locked) { o.Problem = "Windows needs it, so it was left alone."; continue; }
                if (t.Kind == Kind.Service)
                {
                    string need = Needed(t.Id, batch);
                    if (need != null) { o.Problem = "Left on because " + need + " needs it."; continue; }
                }
                o.Problem = Set(t, States.Off(t.Kind, DateTime.UtcNow)); o.Ok = o.Problem == "";
            }
            var waiting = r.Items.Where(o => o.Ok && o.Target.Kind == Kind.Service && _sys.IsRunning(o.Target.Id)).ToList();
            foreach (var o in waiting.OrderBy(x => _sys.NeededBy(x.Target.Id).Count))
            {
                if (progress != null) progress(o.Target, n);
                o.Stopped = _sys.Stop(o.Target.Id); o.NeedsRestart = !o.Stopped; if (o.Stopped) o.Target.Running = false;
            }
            foreach (var rule in r.Items.Where(o => o.Ok && o.Target.Rule != null && o.Target.Rule.Tray != null).Select(o => o.Target.Rule).Distinct()) r.Closed += _sys.CloseTray(rule.Tray);

            if (wasOnline && r.Items.Any(o => o.Ok && o.Target.Rule != null && o.Target.Rule.Network))
            {
                bool back = false;
                for (int i = 0; i < 15 && !back; i++) { back = _sys.Online(); if (!back) _sys.Wait(1000); }
                if (!back)
                {
                    r.NetworkRestored = true;
                    foreach (var o in r.Items.Where(x => x.Ok && x.Target.Rule != null && x.Target.Rule.Network))
                    {
                        Change c; if (Changes.TryGetValue(o.Target.Key, out c)) Undo(c);
                        o.Ok = false; o.Stopped = false; o.NeedsRestart = false; o.Problem = "Turned back on because the network went down.";
                    }
                }
            }
            return r;
        }

        string Needed(string service, HashSet<string> batch)
        {
            foreach (string d in _sys.NeededBy(service))
            {
                if (batch.Contains(d)) continue;
                string s = _sys.Read(Kind.Service, d); if (s == null) continue;
                if (States.Start(s) == 2 || States.Start(s) != 4 && _sys.IsRunning(d)) return d;
            }
            return null;
        }

        /// <summary>"" = done. Writes the original down first, and reads the result back, because Windows can ignore a change without an error.</summary>
        public string Set(Target t, string state)
        {
            string now;
            try { now = _sys.Read(t.Kind, t.Id); } catch (Exception e) { return e.Message; }
            if (now == null) return "It is not on this computer any more.";
            if (States.Same(t.Kind, now, state)) { t.State = now; return ""; }
            Change old; Changes.TryGetValue(t.Key, out old);
            bool back = old != null && States.Same(t.Kind, old.Before, state);
            var c = old != null
                ? new Change { Kind = old.Kind, Id = old.Id, Name = old.Name, Before = old.Before, WasRunning = old.WasRunning, After = state, When = DateTime.UtcNow, Group = old.Group }
                : new Change { Kind = t.Kind, Id = t.Id, Name = t.Name, Before = now, WasRunning = t.Kind == Kind.Service && _sys.IsRunning(t.Id), After = state, When = DateTime.UtcNow, Group = t.Family ?? "" };
            string write = back ? old.Before : state;
            try
            {
                if (!back) _sys.SaveChange(c);
                _sys.Write(t.Kind, t.Id, write);
                string got = _sys.Read(t.Kind, t.Id);
                if (got == null || !States.Same(t.Kind, got, write)) throw new InvalidOperationException("Windows did not keep the change.");
                t.State = got;
            }
            catch (Exception e)
            {
                if (!back) { if (old == null) _sys.DropChange(c); else _sys.SaveChange(old); }
                return e.Message;
            }
            if (back) { _sys.DropChange(old); Changes.Remove(t.Key); } else Changes[t.Key] = c;
            return "";
        }

        public string TurnOn(Target t)
        {
            Change c;
            if (Changes.TryGetValue(t.Key, out c) && States.On(t.Kind, c.Before)) { string p = Undo(c); t.State = _sys.Read(t.Kind, t.Id) ?? t.State; if (t.Kind == Kind.Service) t.Running = _sys.IsRunning(t.Id); return p; }
            return Set(t, States.DefaultOn(t.Kind));
        }

        /// <summary>Puts one thing back exactly as it was. "" = done.</summary>
        public string Undo(Change c)
        {
            try
            {
                if (_sys.Read(c.Kind, c.Id) != null)
                {
                    _sys.Write(c.Kind, c.Id, c.Before);
                    string got = _sys.Read(c.Kind, c.Id);
                    if (got == null || !States.Same(c.Kind, got, c.Before)) return "Windows did not keep the change.";
                    if (c.Kind == Kind.Service)
                    {
                        bool run = _sys.IsRunning(c.Id);
                        if (c.WasRunning && !run) { try { _sys.Start(c.Id); } catch (Exception) { } } // it starts with Windows anyway if it cannot start now
                    }
                }
            }
            catch (Exception e) { return e.Message; }
            _sys.DropChange(c); Changes.Remove(c.Key);
            return "";
        }

#if !DEMO
        /// <summary>What the Keep It Off task runs.</summary>
        public static int KeepNow() { var again = new Engine(new WindowsSystem()).Keep(); Log.Write("keep: " + (again.Count == 0 ? "nothing had come back" : "turned off again: " + string.Join(", ", again))); return 0; }

        /// <summary>--undo puts everything back without the window.</summary>
        public static int UndoNow()
        {
            var e = new Engine(new WindowsSystem()); var bad = e.Changes.Values.ToList().Select(c => new { c.Name, Problem = e.Undo(c) }).Where(x => x.Problem != "").ToList();
            System.Windows.MessageBox.Show(bad.Count == 0 ? "Everything is back as it was." : "Some things could not be put back:\n" + string.Join("\n", bad.Select(x => x.Name + ": " + x.Problem)), M15Control.AppInfo.Name);
            return bad.Count == 0 ? 0 : 1;
        }
#endif

        /// <summary>For the task that runs at sign-in: turns off again what an update turned back on. Only things the user turned off here.</summary>
        public List<string> Keep()
        {
            var again = new List<string>();
            var stop = new List<Change>();
            foreach (var c in Changes.Values.Where(x => !States.On(x.Kind, x.After)).ToList())
            {
                string now; try { now = _sys.Read(c.Kind, c.Id); } catch (Exception) { continue; }
                if (now == null || !States.On(c.Kind, now)) continue;
                try { _sys.Write(c.Kind, c.Id, States.Off(c.Kind, DateTime.UtcNow)); again.Add(c.Name); if (c.Kind == Kind.Service) stop.Add(c); } catch (Exception) { }
            }
            foreach (var c in stop) try { if (_sys.IsRunning(c.Id)) _sys.Stop(c.Id); } catch (Exception) { }
            return again;
        }
    }

    /// <summary>One line on screen. A program that starts in several ways (an entry and two services) is one line with one switch.</summary>
    public static class Groups
    {
        public static List<List<Target>> Of(IEnumerable<Target> all)
        {
            return all.GroupBy(t => t.Family ?? t.Key).Select(g => g.ToList()).ToList();
        }

        /// <summary>The same command registered twice becomes one line. Different things with the same name get something to tell them apart.</summary>
        public static void Twins(List<Target> all)
        {
            foreach (var g in all.Where(t => t.Kind != Kind.Service && t.Family == null).GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList())
            {
                var same = g.GroupBy(t => t.Path.Trim(), StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var one in same)
                {
                    var f = one.First(); string own = f.Id.Substring(f.Id.LastIndexOf('\\') + 1), file = Explain.FileName(f.File);
                    bool byFile = file != "" && same.Count(o => Explain.FileName(o.First().File).Equals(file, StringComparison.OrdinalIgnoreCase)) == 1;
                    string name = same.Count == 1 ? f.Name : f.Name + " (" + (byFile ? file : own) + ")";
                    foreach (var t in one) { t.Name = name; if (one.Count() > 1) t.Family = name; }
                }
            }
        }

        /// <summary>What Optimize turns off now.</summary>
        public static List<List<Target>> Plan(IEnumerable<Target> all)
        {
            return Of(all.Where(t => t.Level == Level.Quick && t.Active)).OrderBy(g => g[0].Family == null ? 1 : 0).ThenBy(g => g[0].Family ?? g[0].Name).ToList();
        }

        /// <summary>For Startup Apps: every entry, plus the services of programs that start through a service.</summary>
        public static List<List<Target>> Startup(IEnumerable<Target> all, IDictionary<string, Change> changes)
        {
            return Of(all.Where(t => t.Kind != Kind.Service && t.Kind != Kind.Setting || t.Rule != null && t.Rule.Program && (States.Start(t.State) == 2 || t.Running || changes.ContainsKey(t.Key))));
        }
    }
}
