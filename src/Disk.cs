using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace M15Control
{
    public sealed class Junk { public string File_; public long Size; }

    /// <summary>One kind of file that Windows or the programs make again when they need it.</summary>
    public sealed class JunkKind
    {
        public string Id, Name, Hint; public bool On = true; public string[] Roots; public string[] Names; // Names = only files like these, null = all
        public int Days;            // only files that nobody touched for this long
        public bool Temp;           // a folder where any program leaves things, so work files are looked for and left alone
        public List<Junk> Found = new List<Junk>(); public long Size { get { return Found.Sum(f => f.Size); } }
        public long Bin = -1; public int BinCount; // only the Recycle Bin
    }

    /// <summary>
    /// Finds and deletes files that are safe to lose. It never follows links to other folders, never leaves the folders in its list, and deletes only files that were shown.
    /// </summary>
    public static class Cleaner
    {
        /// <summary>Things people make. Programs keep unsaved work in the temporary folder, and Blender does it with every file.</summary>
        static readonly HashSet<string> Work = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".psd", ".psb", ".kra", ".xcf", ".aep", ".prproj", ".drp", ".fbx", ".obj", ".glb", ".gltf", ".usd", ".usdc", ".abc", ".ma", ".mb", ".max", ".c4d", ".ztl", ".spp", ".sbs", ".exr", ".hdr", ".tif", ".tiff", ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".heic", ".tga", ".dds", ".svg", ".ai", ".eps", ".indd", ".raw", ".cr2", ".cr3", ".nef", ".arw", ".dng", ".stl", ".3mf", ".step", ".stp", ".dwg", ".skp", ".uasset", ".sbsar", ".mp3", ".m4a", ".ogg", ".aac", ".wma", ".wmv", ".m4v", ".mxf", ".srt", ".mid", ".html", ".htm", ".eml", ".msg", ".epub", ".tex", ".json", ".xml", ".cpp", ".java", ".ps1", ".bat", ".mp4", ".mov", ".mkv", ".avi", ".webm", ".wav", ".flac", ".aup", ".aup3", ".als", ".flp",
            ".doc", ".docx", ".docm", ".asd", ".wbk", ".xls", ".xlsx", ".xlsm", ".xlsb", ".csv", ".ppt", ".pptx", ".pdf", ".odt", ".ods", ".txt", ".md", ".rtf", ".zip", ".7z", ".rar", ".pst", ".ost", ".kdbx", ".key", ".pem", ".sql", ".db", ".sqlite", ".py", ".cs", ".js", ".ts", ".ipynb" };

        /// <summary>Whether a file in a temporary folder may be somebody's work.</summary>
        public static bool IsWork(string path)
        {
            string name = Path.GetFileName(path), low = path.ToLowerInvariant(); if (Work.Contains(Path.GetExtension(name))) return true;
            return low.Contains(".blend") || low.Contains("\\blender") || low.Contains("autosave") || low.Contains("autorecover") || low.Contains("recovery") || low.Contains("backup");
        }

        public static List<JunkKind> Kinds()
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows), local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), data = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return new List<JunkKind>
            {
                new JunkKind { Id = "temp", Name = "Temporary Files", Hint = "Left behind by programs and installers, untouched for more than a week.", Days = 7, Temp = true, Roots = new[] { Path.Combine(local, "Temp"), Path.Combine(win, "Temp") } },
                new JunkKind { Id = "update", Name = "Old Updates", Hint = "Files from past updates. Windows downloads again whatever it still needs.", Days = 7, Roots = new[] { Path.Combine(win, "SoftwareDistribution\\Download"), Path.Combine(win, "ServiceProfiles\\NetworkService\\AppData\\Local\\Microsoft\\Windows\\DeliveryOptimization\\Cache") } },
                new JunkKind { Id = "crash", Name = "Crash Reports", Hint = "Records of programs that stopped working. Only useful to look into a crash.", Days = 1, Roots = new[] { Path.Combine(local, "CrashDumps"), Path.Combine(win, "Minidump"), Path.Combine(win, "LiveKernelReports"), Path.Combine(data, "Microsoft\\Windows\\WER\\ReportArchive"), Path.Combine(data, "Microsoft\\Windows\\WER\\ReportQueue"), Path.Combine(local, "Microsoft\\Windows\\WER") } },
                new JunkKind { Id = "shader", Name = "Graphics Cache", Hint = "Games and Blender make them again, so their next start can take longer.", On = false, Roots = new[] { Path.Combine(local, "NVIDIA\\DXCache"), Path.Combine(local, "NVIDIA\\GLCache"), Path.Combine(local, "D3DSCache") } },
                new JunkKind { Id = "thumbs", Name = "Thumbnails", Hint = "The small pictures in folders. Windows draws them again as you open each one.", On = false, Roots = new[] { Path.Combine(local, "Microsoft\\Windows\\Explorer") }, Names = new[] { "thumbcache_*.db", "iconcache_*.db" } },
                new JunkKind { Id = "bin", Name = "Recycle Bin", Hint = "What you deleted. Look inside first, because this cannot be undone.", On = false, Roots = new string[0] },
            };
        }

        static bool Link(FileSystemInfo f) { return (f.Attributes & FileAttributes.ReparsePoint) != 0; }

        /// <summary>Fills "Found". Folders that Windows does not let anyone open are skipped.</summary>
        public static void Find(JunkKind k, DateTime now, Func<bool> stop)
        {
            k.Found.Clear(); if (k.Id == "bin") { Bin(k); return; }
            foreach (string root in k.Roots) { var d = new DirectoryInfo(root); try { if (!d.Exists || Link(d)) continue; } catch (IOException) { continue; } Walk(d, k, now, stop); }
        }

        static void Walk(DirectoryInfo d, JunkKind k, DateTime now, Func<bool> stop)
        {
            if (stop()) return; List<FileSystemInfo> all; try { all = d.EnumerateFileSystemInfos().ToList(); } catch (IOException) { return; } catch (UnauthorizedAccessException) { return; } catch (System.Security.SecurityException) { return; }
            foreach (var x in all)
                try
                {
                    if (Link(x)) continue; if (k.Temp && IsWork(x.FullName)) continue; // a folder with a name like that is left whole
                    var sub = x as DirectoryInfo; if (sub != null) { if (k.Names == null) Walk(sub, k, now, stop); continue; }
                    if (Fits((FileInfo)x, k, now)) k.Found.Add(new Junk { File_ = x.FullName, Size = ((FileInfo)x).Length });
                }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        static bool Fits(FileInfo f, JunkKind k, DateTime now)
        {
            if (k.Names != null && !k.Names.Any(n => Like(f.Name, n))) return false; if (k.Temp && IsWork(f.FullName)) return false;
            return k.Days == 0 || (now - f.LastWriteTime).TotalDays >= k.Days && (now - f.CreationTime).TotalDays >= k.Days;
        }
        static bool Like(string name, string pattern) { var p = pattern.Split('*'); return name.StartsWith(p[0], StringComparison.OrdinalIgnoreCase) && name.EndsWith(p[1], StringComparison.OrdinalIgnoreCase); }

        /// <summary>Inside one of its folders, and no folder on the way is a link that was put there meanwhile.</summary>
        static bool Inside(string file, JunkKind k)
        {
            string full = Path.GetFullPath(file); string root = k.Roots.FirstOrDefault(r => full.StartsWith(r.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)); if (root == null) return false;
            for (var d = new DirectoryInfo(Path.GetDirectoryName(full)); d != null && d.FullName.Length >= root.TrimEnd('\\', '/').Length; d = d.Parent) if (Link(d)) return false; return true;
        }

        public sealed class Result { public long Freed; public int Files, Left; }

        /// <summary>Deletes what was found and still fits. A file in use stays.</summary>
        public static Result Delete(JunkKind k, DateTime now, Func<bool> stop)
        {
            var r = new Result(); if (k.Id == "bin") { long was = k.Bin; if (SHEmptyRecycleBin(IntPtr.Zero, null, 7) == 0) { r.Freed = Math.Max(0, was); r.Files = k.BinCount; } else r.Left = k.BinCount; Bin(k); return r; }
            var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var j in k.Found)
            {
                if (stop()) break;
                try
                {
                    var f = new FileInfo(j.File_); if (!f.Exists) continue; if (Link(f) || !Inside(j.File_, k) || !Fits(f, k, now)) { r.Left++; continue; }
                    long size = f.Length; if (f.IsReadOnly) f.IsReadOnly = false; f.Delete(); r.Freed += size; r.Files++; folders.Add(f.DirectoryName);
                }
                catch (IOException) { r.Left++; } catch (UnauthorizedAccessException) { r.Left++; }
            }
            foreach (string d in folders.OrderByDescending(x => x.Length)) Empty(d, k); return r;
        }

        /// <summary>Removes the folders that were left empty, up to the one in the list, which stays.</summary>
        static void Empty(string folder, JunkKind k)
        {
            try { while (folder != null && !k.Roots.Any(r => folder.TrimEnd('\\', '/').Equals(r.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) && Inside(Path.Combine(folder, "x"), k) && !Directory.EnumerateFileSystemEntries(folder).Any()) { Directory.Delete(folder, false); folder = Path.GetDirectoryName(folder); } }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        static void Bin(JunkKind k) { var i = new BinInfo { Size = Marshal.SizeOf(typeof(BinInfo)) }; try { if (SHQueryRecycleBin(null, ref i) == 0) { k.Bin = i.Bytes; k.BinCount = (int)Math.Min(int.MaxValue, i.Items); return; } } catch (EntryPointNotFoundException) { } k.Bin = 0; k.BinCount = 0; }

        [StructLayout(LayoutKind.Sequential)] struct BinInfo { public int Size; public long Bytes, Items; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string root, ref BinInfo i);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr h, string root, int flags);
    }

    /// <summary>A folder and what is in it. Small things are only counted.</summary>
    public sealed class Folder
    {
        public string Path_, Name; public long Size; public bool File_; public Folder Up; public List<Folder> In = new List<Folder>(); public int Denied;
        const long Small = 1 << 20;

        /// <summary>Adds up a folder without following links. "seen" gets the running total. Only reads.</summary>
        public static Folder Scan(string path, Func<bool> stop, Action<long> seen) { long total = 0; int last = Environment.TickCount; return Read(new DirectoryInfo(path), null, stop, n => { total += n; int now = Environment.TickCount; if (unchecked(now - last) > 200) { last = now; seen(total); } }); }

        static Folder Read(DirectoryInfo d, Folder up, Func<bool> stop, Action<long> add)
        {
            var f = new Folder { Path_ = d.FullName, Name = d.Name, Up = up }; if (stop()) return f; IEnumerator<FileSystemInfo> all = null;
            try
            {
                all = d.EnumerateFileSystemInfos().GetEnumerator();
                while (true)
                {
                    try { if (!all.MoveNext()) break; } catch (UnauthorizedAccessException) { f.Denied++; break; } catch (IOException) { f.Denied++; break; }
                    var x = all.Current; try { if ((x.Attributes & FileAttributes.ReparsePoint) != 0 && ((x.Attributes & FileAttributes.Directory) != 0 || (x.Attributes & FileAttributes.Offline) != 0)) continue; } catch (IOException) { continue; }
                    var sub = x as DirectoryInfo; if (sub != null) { var c = Read(sub, f, stop, add); f.Size += c.Size; f.Denied += c.Denied; if (c.Size >= Small) f.In.Add(c); continue; }
                    long n = 0; try { n = ((FileInfo)x).Length; } catch (IOException) { } f.Size += n; add(n); if (n >= 50 * Small) f.In.Add(new Folder { File_ = true, Path_ = x.FullName, Name = x.Name, Size = n, Up = f });
                }
            }
            catch (UnauthorizedAccessException) { f.Denied++; } catch (IOException) { f.Denied++; } catch (System.Security.SecurityException) { f.Denied++; }
            finally { if (all != null) all.Dispose(); }
            f.In = f.In.OrderByDescending(c => c.Size).ToList(); return f;
        }
    }

    /// <summary>What the Disk page needs from the computer.</summary>
    public interface IDisk
    {
        List<JunkKind> Kinds(); void Find(JunkKind k, Func<bool> stop); Cleaner.Result Delete(JunkKind k, Func<bool> stop); Folder Scan(string path, Func<bool> stop, Action<long> seen);
        /// <summary>Drives and the user's folder: path, name, free bytes and all bytes.</summary>
        List<string[]> Places(); void Show(string path);
    }

    public sealed class WindowsDisk : IDisk
    {
        public List<JunkKind> Kinds() { return Cleaner.Kinds(); }
        public void Find(JunkKind k, Func<bool> stop) { Cleaner.Find(k, DateTime.Now, stop); }
        public Cleaner.Result Delete(JunkKind k, Func<bool> stop) { return Cleaner.Delete(k, DateTime.Now, stop); }
        public Folder Scan(string path, Func<bool> stop, Action<long> seen) { return Folder.Scan(path, stop, seen); }
        public List<string[]> Places()
        {
            var list = new List<string[]> { new[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Your Folder", "", "" } };
            foreach (var d in DriveInfo.GetDrives()) try { if (d.DriveType == DriveType.Fixed && d.IsReady) list.Add(new[] { d.Name, "Drive " + d.Name.Substring(0, 1), d.AvailableFreeSpace.ToString(), d.TotalSize.ToString() }); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            return list;
        }
        public void Show(string path)
        {
            string arg = path == "bin" ? "shell:RecycleBinFolder" : File.Exists(path) ? "/select,\"" + path + "\"" : "\"" + path + "\"";
            using (Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), arg) { UseShellExecute = false })) { }
        }
    }

    public sealed class FakeDisk : IDisk
    {
        public readonly List<string> Did = new List<string>();
        public List<JunkKind> Kinds() { return Cleaner.Kinds(); }
        public void Find(JunkKind k, Func<bool> stop)
        {
            k.Found.Clear(); if (Did.Contains("delete " + k.Id)) { k.Bin = k.Id == "bin" ? 0 : -1; return; } if (k.Id == "bin") { k.Bin = 5400L << 20; k.BinCount = 38; return; }
            int n = k.Id == "temp" ? 214 : k.Id == "update" ? 61 : k.Id == "crash" ? 7 : k.Id == "shader" ? 96 : 12; for (int i = 0; i < n; i++) k.Found.Add(new Junk { File_ = k.Roots[0] + "\\old" + i + ".tmp", Size = (long)(4 + i * 37 % 60) << 20 });
        }
        public Cleaner.Result Delete(JunkKind k, Func<bool> stop) { Did.Add("delete " + k.Id); return new Cleaner.Result { Freed = k.Id == "bin" ? k.Bin : k.Size, Files = k.Found.Count, Left = k.Id == "temp" ? 3 : 0 }; }
        static Folder F(string name, double gb, params Folder[] c) { return new Folder { Name = name, Size = (long)(gb * (1L << 30)), In = c.ToList() }; }
        static void Link(Folder f, string path) { f.Path_ = path; foreach (var c in f.In) { c.Up = f; Link(c, path + "\\" + c.Name); } }
        public Folder Scan(string path, Func<bool> stop, Action<long> seen)
        {
            var movie = F("Recording.mp4", 9.8); movie.File_ = true;
            var f = F("Demo", 412, F("Desktop", 214, F("Videos", 188, F("Exports", 121), F("Textures", 48), F("Caches", 19)), F("Projects", 14), F("Documents", 9)), F("AppData", 86, F("Local", 71, F("Google", 22), F("NVIDIA", 9), F("Temp", 6)), F("Roaming", 15)), F("Videos", 63, movie, F("Captures", 41)), F("Downloads", 31), F("Documents", 14), F("Pictures", 4)); Link(f, path); return f;
        }
        public List<string[]> Places() { return new List<string[]> { new[] { "C:\\Users\\Demo", "Your Folder", "", "" }, new[] { "C:\\", "Drive C", (186L << 30).ToString(), (953L << 30).ToString() } }; }
        public void Show(string path) { Did.Add("show " + path); }
    }

    /// <summary>The Disk tab of Optimize.</summary>
    sealed class DiskPanel
    {
        readonly IDisk _disk; readonly Action<string> _log; List<JunkKind> _kinds; readonly StackPanel _rows = new StackPanel(), _folders = new StackPanel(); readonly TextBlock _total = Kit.H("Looking…", 20), _note = Kit.Gray(""), _where = Kit.Line(""), _free = Kit.Gray("", 12); readonly Button _clean, _scan, _up, _open; readonly Dictionary<string, CheckBox> _ticks = new Dictionary<string, CheckBox>(); public readonly Ask Ask = new Ask();
        Folder _at; string _place; volatile bool _stop; bool _busy, _scanning, _started; public FrameworkElement View { get; private set; } readonly Border _places = new Border();

        public DiskPanel(IDisk disk, Action<string> log)
        {
            _disk = disk; _log = log; var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            _clean = Kit.Flat("Clean", Clean); _clean.FontSize = 14; _clean.IsEnabled = false; _note.Margin = new Thickness(0, 3, 0, 0); _total.TextWrapping = TextWrapping.Wrap;
            var keep = Kit.Gray("Files that people make, such as Blender scenes, documents, images and videos, are left alone in the temporary folders. See Files lists the rest.", 12); g.Children.Add(Kit.Card(new DockPanel { Children = { Kit.At(new DockPanel { Children = { Kit.At(_clean, Dock.Right, 12), new StackPanel { Children = { _total, _note } } } }, Dock.Top, 0, 0, 0, 12), Kit.At(keep, Dock.Bottom, 0, 8), Kit.Scroll(_rows) } }));

            _scan = Kit.Flat("Scan", Scan); _up = Kit.Flat("Up", () => { if (_at != null && _at.Up != null) { _at = _at.Up; Draw_(); } }); _open = Kit.Flat("Open Folder", () => { if (_at != null) _disk.Show(_at.Path_); }); _up.IsEnabled = _open.IsEnabled = false; _free.Margin = new Thickness(0, 8, 0, 0);
            g.Children.Add(Kit.Cell(Kit.Card(new DockPanel { Children = { Kit.At(new DockPanel { Children = { Kit.At(_scan, Dock.Right), Kit.H("Biggest Folders", 18) } }, Dock.Top, 0, 0, 0, 8), Kit.At(_places, Dock.Top, 0, 0, 0, 8), Kit.At(new DockPanel { Children = { Kit.At(_open, Dock.Right, 8), Kit.At(_up, Dock.Right, 8), _where } }, Dock.Top, 0, 0, 0, 8), Kit.At(_free, Dock.Bottom, 0, 8), Kit.Scroll(_folders) } }), 0, 2));
            g.Children.Add(Ask); Grid.SetColumnSpan(Ask, 3); View = g;
        }

        /// <summary>The tab was opened. It looks once; deleting or Check Again looks again.</summary>
        public async void Open() { if (_busy || _scanning) return; bool first = !_started; _started = true; await Look(); if (!first) return; Places(); Hint("Pick where to look and press Scan. Click a folder to see what is inside. Nothing is deleted here."); }

        void Hint(string s) { _folders.Children.Clear(); _folders.Children.Add(Kit.Gray(s)); _where.Text = ""; }

        void Places()
        {
            var all = _disk.Places(); _place = all[0][0]; Action free = () => { var d = all.FirstOrDefault(p => p[2] != "" && _place.StartsWith(p[0], StringComparison.OrdinalIgnoreCase)); _free.Text = d == null ? "" : Kit.Size(long.Parse(d[2])) + " free of " + Kit.Size(long.Parse(d[3])) + " on drive " + d[0].Substring(0, 1) + "."; };
            _places.Child = Kit.Pills("disk place", all.Take(4).Select(p => new[] { p[0], p[1] }), _place, v => { _place = v; free(); }); free();
        }

        async Task Look()
        {
            if (_busy) return; _busy = true; _clean.IsEnabled = false; _total.Text = Ui.T("Looking…"); _note.Text = Ui.T("Nothing is deleted until you press Clean."); var on = _kinds == null ? null : _kinds.ToDictionary(k => k.Id, k => k.On);
            _kinds = await Task.Run(() => { var all = _disk.Kinds(); foreach (var k in all) _disk.Find(k, () => false); return all; }); if (on != null) foreach (var k in _kinds) k.On = on[k.Id]; _busy = false; Rows();
        }

        static long SizeOf(JunkKind k) { return k.Id == "bin" ? Math.Max(0, k.Bin) : k.Size; }
        static int CountOf(JunkKind k) { return k.Id == "bin" ? k.BinCount : k.Found.Count; }
        List<JunkKind> Picked { get { return _kinds.Where(k => k.On && CountOf(k) > 0).ToList(); } }

        void Rows()
        {
            _rows.Children.Clear(); _ticks.Clear();
            foreach (var kind in _kinds)
            {
                var k = kind; int n = CountOf(k); var tick = _ticks[k.Id] = Kit.Switch("", k.On && n > 0, v => { k.On = v; Total(); }); tick.IsEnabled = n > 0; System.Windows.Automation.AutomationProperties.SetName(tick, k.Name);
                var see = Kit.Flat(k.Id == "bin" ? "Open" : "See Files", () => See(k)); see.IsEnabled = n > 0; var size = Kit.H(n == 0 ? "–" : Kit.Size(SizeOf(k)), 14); var hint = Kit.Gray(k.Hint, 12); hint.Margin = new Thickness(0, 2, 0, 0);
                _rows.Children.Add(Kit.Box(new DockPanel { Children = { Kit.At(tick, Dock.Right, 10), Kit.At(see, Dock.Right, 12), new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { new DockPanel { Children = { Kit.At(size, Dock.Right, 10), Kit.H(k.Name, 13.5) } }, hint } } } }));
            }
            Total();
        }

        void Total() { long b = Picked.Sum(k => SizeOf(k)); _total.Text = Ui.T(b == 0 ? "Nothing selected to clean." : Kit.Size(b) + " can go."); _clean.IsEnabled = b > 0; }

        /// <summary>Every file of one kind, the biggest first.</summary>
        void See(JunkKind k)
        {
            if (k.Id == "bin") { _disk.Show("bin"); return; }
            var list = new ListBox { Height = 300, Background = Draw.B(0x0F1012), Foreground = Draw.B(Kit.Text), BorderThickness = new Thickness(0), FontSize = 12, ItemsSource = k.Found.OrderByDescending(f => f.Size).Select(f => Kit.Size(f.Size).PadLeft(9) + "   " + f.File_).ToList() }; ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Auto); VirtualizingPanel.SetIsVirtualizing(list, true); VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
            var t = Ask.Show(k.Name, k.Found.Count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " files, " + Kit.Size(k.Size) + ".", "OK", false, list);
        }

        async void Clean()
        {
            if (_busy) return; var bin = _kinds.First(k => k.Id == "bin"); if (bin.On) { _busy = true; try { await Task.Run(() => _disk.Find(bin, () => false)); } finally { _busy = false; } Rows(); } var picked = Picked; if (picked.Count == 0) return; // it is emptied whole, so what it says must be from now
            string what = string.Join("\n", picked.Select(k => k.Name + ": " + CountOf(k).ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + (CountOf(k) == 1 ? " file, " : " files, ") + Kit.Size(SizeOf(k))));
            if (!await Ask.Show("Delete " + Kit.Size(picked.Sum(k => SizeOf(k))) + "?", what + "\n\nThey do not go to the Recycle Bin, so this cannot be undone. See Files lists each one.", "Delete")) return;
            if (_busy) return; _busy = true; _clean.IsEnabled = false; _total.Text = Ui.T("Cleaning…"); long freed = 0; int files = 0, left = 0;
            try { await Task.Run(() => { foreach (var k in picked) { var r = _disk.Delete(k, () => false); freed += r.Freed; files += r.Files; left += r.Left; _log("disk: " + k.Id + " " + r.Files + " files, " + r.Freed + " bytes, left " + r.Left); } }); } finally { _busy = false; }
            await Look(); _note.Text = Ui.T(Kit.Size(freed) + " freed." + (left == 0 ? "" : " " + left.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + (left == 1 ? " file is" : " files are") + " in use and stayed.")); if (_place != null) { string p = _place; Places(); }
        }

        async void Scan()
        {
            if (_scanning) { _stop = true; return; } if (_place == null) return;
            _scanning = true; _stop = false; _scan.Content = Ui.T("Stop"); string place = _place; Hint("Adding up the files. A big drive can take a few minutes…"); _up.IsEnabled = _open.IsEnabled = false;
            Folder f = null; try { f = await Task.Run(() => _disk.Scan(place, () => _stop, n => _where.Dispatcher.BeginInvoke((Action)(() => { if (_scanning) _where.Text = Kit.Size(n) + " so far"; })))); } finally { _scanning = false; _scan.Content = Ui.T("Scan"); }
            if (_stop) { Hint("The scan was stopped."); return; } _at = f; Draw_();
        }

        void Draw_()
        {
            _folders.Children.Clear(); _where.Text = _at.Path_ + "  ·  " + Kit.Size(_at.Size); _where.ToolTip = _at.Path_; _up.IsEnabled = _at.Up != null; _open.IsEnabled = true; long most = _at.In.Count == 0 ? 1 : Math.Max(1, _at.In[0].Size);
            foreach (var c in _at.In.Take(40))
            {
                var f = c; var bar = new Border { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Stretch, RenderTransform = new ScaleTransform(Math.Max(0.01, c.Size / (double)most), 1), Margin = new Thickness(0, 5, 0, 0) }; bar.SetResourceReference(Border.BackgroundProperty, "Accent");
                var size = Kit.H(Kit.Size(c.Size), 13); var name = Kit.Line(c.Name); name.ToolTip = c.Path_; var row = Kit.Style(new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 6) }, "Flat"); var body = new StackPanel { Children = { new DockPanel { Children = { Kit.At(size, Dock.Right, 10), name } }, bar } }; row.Content = body; row.SizeChanged += (s, e) => body.Width = Math.Max(20, row.ActualWidth - 27);
                row.ToolTip = Ui.T(f.File_ ? "Show it in its folder" : f.In.Count == 0 ? "Open this folder" : "See what is inside"); row.Click += (s, e) => { if (f.File_ || f.In.Count == 0) _disk.Show(f.Path_); else { _at = f; Draw_(); } }; _folders.Children.Add(row);
            }
            if (_at.In.Count == 0) _folders.Children.Add(Kit.Gray("Only small files here.")); else if (_at.Denied > 0 && _at.Up == null) _folders.Children.Add(Kit.Gray(_at.Denied + " folders are closed to everyone but Windows, so they are not counted.", 12));
        }

        /// <summary>Check Again.</summary>
        public async void Again() { if (_started) await Look(); }
        public void Stop() { _stop = true; }
    }
}
