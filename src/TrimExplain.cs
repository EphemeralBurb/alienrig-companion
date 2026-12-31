using System;
using System.IO;
using System.Text.RegularExpressions;

namespace RigTrim
{
    /// <summary>Plain words for the startup entries that the catalog does not know, from what the entry itself says: its command, its file and its publisher.</summary>
    public static class Explain
    {
        static Regex R(string p) { return new Regex(p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }

        /// <summary>These run something else, so their own name says nothing.</summary>
        public static readonly Regex Hosts = R(@"^(cmd|rundll32|regsvr32|powershell|pwsh|wscript|cscript|mshta|conhost|explorer|update|python\w*|java\w*)\.exe$");
        static readonly Regex Script = R(@"""([^""]+\.(ps1|bat|cmd|vbs|js|pyw?|jar))""|'([^']+\.(ps1|bat|cmd|vbs|js|pyw?|jar))'|((?:[a-z]:\\|%\w+%|\\\\)[^""']*?\.(ps1|bat|cmd|vbs|js|pyw?|jar))\b|(\S+\.(ps1|bat|cmd|vbs|js|pyw?|jar))\b");
        static readonly Regex Hidden = R(@"-e(nc|ncodedcommand)?\s+[A-Za-z0-9+/=]{20,}|DownloadString|DownloadFile|Invoke-WebRequest|\biwr\b|\birm\b|https?://");

        /// <summary>The last part of a path. Also for paths that Path.GetFileName rejects.</summary>
        public static string FileName(string path) { string p = (path ?? "").Trim().TrimEnd('\\'); return p.Substring(Math.Max(p.LastIndexOf('\\'), p.LastIndexOf('/')) + 1); }

        /// <summary>Finds the file that really runs: for PowerShell and the like, the script.</summary>
        public static void Locate(Target t, string exe, string command)
        {
            t.File = exe ?? ""; string name = FileName(t.File); if (name.Length > 0 && name.IndexOf('.') < 0) name += ".exe";
            if (Hosts.IsMatch(name))
            {
                var m = Script.Match(command.Length > t.File.Length && command.StartsWith(t.File) ? command.Substring(t.File.Length) : command);
                if (m.Success) t.File = Environment.ExpandEnvironmentVariables(m.Groups[1].Value + m.Groups[3].Value + m.Groups[5].Value + m.Groups[7].Value);
            }
            t.Missing = Gone(t.File);
        }

        /// <summary>Only when it is certain: a file on a drive that is there, and not in the Store folder, which Windows hides.</summary>
        static bool Gone(string file)
        {
            try
            {
                if (!M15Control.Guard.Here(file) || file.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0 || file.IndexOf('%') >= 0) return false;
                return Directory.Exists(file.Substring(0, 3)) && !File.Exists(file) && !File.Exists(file + ".exe");
            }
            catch (Exception) { return false; }
        }

        public static bool Gone(Target t)
        {
            if (!t.Missing) return false;
            t.Level = Level.Normal; t.Note = "Points to a file that is not there any more, so it does nothing."; t.Off = "Nothing changes. It is probably left from a program that you removed."; return true;
        }

        sealed class Guess { public Regex Match; public Level Level; public string Note, Off; }
        static readonly Guess[] Guesses =
        {
            new Guess { Match = R(@"\baudio|\bsound|\bmic(rophone)?\b"), Level = Level.Caution, Note = "It looks like part of the audio software.", Off = "Sound effects or microphone features may stop." },
            new Guess { Match = R(@"touch ?pad|\bmouse|keyboard|hot ?key|bluetooth|\bdriver|fingerprint"), Level = Level.Caution, Note = "It looks like support for a device of the laptop.", Off = "Special buttons or settings of that device may stop." },
            new Guess { Match = R(@"\bupdat|updater|\bupgrade"), Level = Level.Optional, Note = "It looks for updates.", Off = "Updates wait until you look for them in the program." },
            new Guess { Match = R(@"sync\b|\bcloud|back ?up"), Level = Level.Caution, Note = "It looks like something that syncs or backs up files.", Off = "Nothing syncs until you open it." },
            new Guess { Match = R(@"launcher|\bgames?\b"), Level = Level.Optional, Note = "It looks like a game store or launcher.", Off = "You open it yourself, or it opens with a game." },
            new Guess { Match = R(@"telemetry|usage data|feedback|experience improvement"), Level = Level.Optional, Note = "It looks like something that sends usage data.", Off = "Nothing should change for you." },
        };

        static string By(string company) { return company == "" || company == "Microsoft Store App" ? "" : ", by " + company.TrimEnd('.'); }
        static string Made(string company) { string by = By(company); return by == "" ? "" : " Made by " + by.Substring(5) + "."; }
        static string Sentence(string s) { s = Regex.Replace(s, @"\s+", " ").Trim(); if (s.Length > 170) s = s.Substring(0, 170).TrimEnd() + "…"; return s.EndsWith(".") || s.EndsWith("…") || s.EndsWith("!") ? s : s + "."; }

        public static void Unknown(Target t, bool hardware)
        {
            t.Level = Level.Normal; if (Gone(t)) return;
            string file = FileName(t.File), exe = FileName(t.Path.Trim('"')); bool script = R(@"\.(ps1|bat|cmd|vbs|js|pyw?|jar)$").IsMatch(file), host = Hosts.IsMatch(file);
            if (script || host)
            {
                t.Off = "It does not run. Keep it if you, or a program you use, set it up.";
                t.Note = script ? "Runs the script " + file + " when you sign in." : "Runs a command with " + file + " when you sign in.";
                if (t.About != "") t.Note = Sentence(t.About) + " " + t.Note;
                if (Hidden.IsMatch(t.Path)) { t.Note = t.Note.TrimEnd('.') + ", and the command is hidden or downloads something. Check it if you do not know it."; }
                return;
            }
            string text = t.Name + "\n" + t.Id.Substring(t.Id.LastIndexOf('\\') + 1) + "\n" + file + "\n" + t.About;
            foreach (var g in Guesses)
                if (g.Match.IsMatch(text)) { t.Level = g.Level; t.Note = t.About != "" ? Sentence(t.About) : g.Note + Made(t.Company); t.Off = g.Off; return; }
            if (hardware) { t.Level = Level.Caution; t.Note = t.About != "" ? Sentence(t.About) : "Part of a driver or of the laptop's own software." + Made(t.Company); t.Off = "Some feature of the laptop may stop."; return; }
            t.Note = t.About != "" ? Sentence(t.About) : "Opens " + t.Name + By(t.Company) + ", when you sign in."; t.Off = "It stays closed until you open it yourself.";
            if (t.About == "" && t.Company == "" && t.Kind != Kind.Store) t.Note += " The file does not say who made it.";
        }
    }
}
