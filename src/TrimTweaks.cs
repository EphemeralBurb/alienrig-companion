using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace RigTrim
{
    /// <summary>
    /// Windows options that cost power, memory or attention. Nothing here is changed by the Optimize button: each one is a switch.
    /// The state keeps every registry value as it was, also "it was not there", so Undo leaves no trace.
    /// </summary>
    public static class Tweaks
    {
        public sealed class Value { public string Path, Name; public int Off; public int? On; } // On = null: not there, which is how Windows comes
        public sealed class Tweak { public string Id, Name, Note, Without, When; public Value[] Values; }

        const string User = @"HKCU\Software\Microsoft\Windows\CurrentVersion\", Rules = @"SOFTWARE\Policies\Microsoft\", Now = "Applies right away.", Later = "Applies after you sign in again.", Restart = "Applies after a restart.";
        static Value V(string path, string name, int off, int? on) { return new Value { Path = path, Name = name, Off = off, On = on }; }

        public static readonly Tweak[] All =
        {
            new Tweak { Id = "GameRecording", Name = "Background Game Recording", When = Later, Note = "Windows can record the last minutes of a game. It uses the graphics card while you play.", Without = "The Xbox Game Bar cannot record. NVIDIA and OBS still can.",
                Values = new[] { V(User + "GameDVR", "AppCaptureEnabled", 0, 1), V(@"HKCU\System\GameConfigStore", "GameDVR_Enabled", 0, 1) } },
            new Tweak { Id = "Edge", Name = "Edge in the Background", When = "Applies the next time Edge closes.", Note = "Edge starts before you open it and keeps running after you close it.", Without = "It opens a little slower. Edge will say it is managed by an organization: that is this switch.",
                Values = new[] { V(@"HKLM\" + Rules + "Edge", "StartupBoostEnabled", 0, null), V(@"HKLM\" + Rules + "Edge", "BackgroundModeEnabled", 0, null) } },
            new Tweak { Id = "Widgets", Name = "Widgets and News", When = Restart, Note = "The weather and news panel. It keeps several processes open.", Without = "The panel and its taskbar button go away.",
                Values = new[] { V(@"HKLM\" + Rules + "Dsh", "AllowNewsAndInterests", 0, null) } },
            new Tweak { Id = "WebSearch", Name = "Web Results in Start", When = Later, Note = "What you type in Start is also searched on the web.", Without = "Start only looks for your apps, files and settings, so it answers sooner.",
                Values = new[] { V(@"HKCU\" + Rules + @"Windows\Explorer", "DisableSearchBoxSuggestions", 1, null) } },
            new Tweak { Id = "Tips", Name = "Tips and Suggested Apps", When = Now, Note = "Suggestions in Start, tips, and apps that Windows installs without asking.", Without = "Nothing else changes.",
                Values = new[] { "SilentInstalledAppsEnabled", "SystemPaneSuggestionsEnabled", "SoftLandingEnabled", "SubscribedContent-338388Enabled", "SubscribedContent-338389Enabled", "SubscribedContent-310093Enabled" }.Select(n => V(User + "ContentDeliveryManager", n, 0, 1)).ToArray() },
            new Tweak { Id = "Transparency", Name = "Transparency Effects", When = Now, Note = "The blurred glass of the taskbar, Start and some windows. The graphics card draws it all the time.", Without = "Those parts get a solid color.",
                Values = new[] { V(User + @"Themes\Personalize", "EnableTransparency", 0, 1) } },
            new Tweak { Id = "UpdateSharing", Name = "Sharing Updates With Other PCs", When = Later, Note = "Windows can send updates it downloaded to other computers.", Without = "You still get updates, straight from Microsoft.",
                Values = new[] { V(@"HKLM\" + Rules + @"Windows\DeliveryOptimization", "DODownloadMode", 0, null) } },
            new Tweak { Id = "AdId", Name = "Advertising ID", When = Now, Note = "A number that lets apps show you ads based on what you use.", Without = "You see the same amount of ads, but not chosen for you.",
                Values = new[] { V(User + "AdvertisingInfo", "Enabled", 0, 1) } },
            new Tweak { Id = "FastStartup", Name = "Fast Startup", When = "Applies the next time you shut down.", Note = "Shut Down saves part of Windows to start faster, so drivers never start from zero.", Without = "Starting takes a few seconds more, and Shut Down really shuts down.",
                Values = new[] { V(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0, 1) } },
        };

        public static void List(List<Target> all) { foreach (var t in All) all.Add(Make(t, Read(t.Id))); }
        public static Target Make(Tweak t, string state) { return new Target { Kind = Kind.Setting, Id = t.Id, Name = t.Name, Note = t.Note, Off = t.Without, About = t.When, State = state }; }

        static Tweak Find(string id) { return All.FirstOrDefault(t => t.Id == id); }
        static RegistryKey Open(string path, bool write)
        {
            var root = path.StartsWith("HKLM") ? Registry.LocalMachine : Registry.CurrentUser; string sub = path.Substring(5);
            return write ? root.CreateSubKey(sub) : root.OpenSubKey(sub);
        }

        /// <summary>Off only when every value says so.</summary>
        public static string Read(string id)
        {
            var t = Find(id); if (t == null) return null;
            bool off = true; var kept = new List<string>();
            foreach (var v in t.Values)
                using (var k = Open(v.Path, false))
                {
                    object now = k == null ? null : k.GetValue(v.Name); off &= now is int && (int)now == v.Off;
                    kept.Add(now == null ? "-" : now is int ? "d" + now : now is string ? "s" + Convert.ToBase64String(Encoding.UTF8.GetBytes((string)now)) : "?");
                }
            return (off ? "0|" : "1|") + string.Join(";", kept);
        }

        public static void Write(string id, string state)
        {
            var t = Find(id); if (t == null) return;
            var kept = state.Length > 2 ? state.Substring(2).Split(';') : null; bool on = state[0] == '1';
            if (kept != null && (kept.Length != t.Values.Length || kept.Contains("?"))) throw new InvalidOperationException("The original value cannot be put back.");
            if (kept == null && Read(id).Contains("?")) throw new InvalidOperationException("Windows stores it in a way this app does not know, so it was left alone.");
            for (int i = 0; i < t.Values.Length; i++)
            {
                var v = t.Values[i]; object to = !on ? v.Off : (object)v.On;
                if (kept != null) to = kept[i] == "-" ? null : kept[i][0] == 'd' ? (object)int.Parse(kept[i].Substring(1)) : Encoding.UTF8.GetString(Convert.FromBase64String(kept[i].Substring(1)));
                if (to == null) { using (var k = Open(v.Path, false)) if (k == null) continue; }
                using (var k = Open(v.Path, true)) if (to == null) k.DeleteValue(v.Name, false); else k.SetValue(v.Name, to, to is int ? RegistryValueKind.DWord : RegistryValueKind.String);
            }
            IntPtr r; foreach (string what in new[] { "ImmersiveColorSet", "Policy" }) SendMessageTimeout((IntPtr)0xFFFF, 0x1A, IntPtr.Zero, what, 2, 300, out r); // open windows notice it
        }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, string l, int flags, int ms, out IntPtr result);
    }
}
