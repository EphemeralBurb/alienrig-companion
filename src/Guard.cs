using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

// Every Windows library is taken from System32, never from the folder the app was downloaded to.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace M15Control
{
    /// <summary>
    /// The app runs as administrator, so nothing that another program can change may decide what it runs or writes.
    /// It has no code that connects to a network; Tests.cs checks that in the built program.
    /// </summary>
    static class Guard
    {
        static FileStream _me;

        /// <summary>The first thing the app does.</summary>
        public static void Start()
        {
            if (Type.GetType("Mono.Runtime") == null) try // Mono, used for the tests, does not find its own parts like this
            {
                string net = RuntimeEnvironment.GetRuntimeDirectory(); SetDllDirectory(""); AddDllDirectory(net); AddDllDirectory(Path.Combine(net, "WPF"));
                SetDefaultDllDirectories(0x800 | 0x400); // libraries only come from System32 and the two folders of .NET above
            }
            catch (EntryPointNotFoundException) { }
            // While the app is open nobody can put another file in its place, which "Start With Windows" would copy to Program Files.
            try { _me = new FileStream(Assembly.GetExecutingAssembly().Location, FileMode.Open, FileAccess.Read, FileShare.Read); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            try { Plain(Settings.Folder); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        /// <summary>A link in place of the settings folder, or in place of a file in it, would send what the app writes somewhere else. Only the link goes away, not what it points to.</summary>
        public static void Plain(string folder)
        {
            if (Link(folder)) Directory.Delete(folder, false);
            Directory.CreateDirectory(folder);
            foreach (string f in Directory.GetFiles(folder)) if (Link(f)) File.Delete(f);
        }
        static bool Link(string path) { try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; } catch (FileNotFoundException) { return false; } catch (DirectoryNotFoundException) { return false; } }

        /// <summary>
        /// True for a full path on a drive of this computer. Startup entries can name a file on another computer,
        /// and only looking at it would connect to that one and sign in there.
        /// </summary>
        public static bool Here(string path)
        {
            if (path == null || path.Length < 4 || path[1] != ':' || path[2] != '\\' && path[2] != '/' || !(path[0] >= 'A' && path[0] <= 'Z' || path[0] >= 'a' && path[0] <= 'z')) return false;
            uint kind = GetDriveType(path.Substring(0, 2) + "\\"); return kind == 2 || kind == 3 || kind == 5 || kind == 6; // not 4, a network drive
        }

        [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetDefaultDllDirectories(uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr AddDllDirectory(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetDllDirectory(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern uint GetDriveType(string root);
    }
}
