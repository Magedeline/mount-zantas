using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace MountZantas;

// Finds files that another program is holding open, so an install can stop before it changes anything.
static class FileLocks {
    // The existing files among these that can't be replaced right now.
    public static List<string> Locked(IEnumerable<string> files) {
        var l = new List<string>();
        foreach (var f in files) {
            if (!File.Exists(f)) continue;
            try { using var s = new FileStream(f, FileMode.Open, FileAccess.Write, FileShare.None); }
            catch (UnauthorizedAccessException) { }   // permissions, not a lock: the write itself reports that
            catch (IOException) { l.Add(f); }
        }
        return l;
    }

    // Throws, naming the files and (on Windows) the programs, if any of these files is in use.
    public static void Check(IEnumerable<string> files) {
        var locked = Locked(files);
        if (locked.Count == 0) return;
        var names = string.Join(", ", locked.Take(3).Select(Path.GetFileName)) + (locked.Count > 3 ? $" and {locked.Count - 3} more" : "");
        List<string> who = new();
        if (OperatingSystem.IsWindows()) try { who = Holders(locked); } catch { }   // only makes the message more helpful
        throw new Exception((who.Count > 0
            ? $"Game files are in use by {string.Join(", ", who)}. Close it, then try again."
            : "Game files are in use by another program. Close Celeste and any modding tools, then try again.")
            + $" Nothing was changed. (In use: {names})");
    }

    // ----- Windows Restart Manager: which programs have a file open -----
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessInfo {
        public int Pid;
        public System.Runtime.InteropServices.ComTypes.FILETIME Started;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ServiceName;
        public int Type;
        public uint Status;
        public uint Session;
        [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
    }
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmStartSession(out uint session, int flags, string key);
    [DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint session);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    static extern int RmRegisterResources(uint session, uint files, string[] names, uint apps, IntPtr app, uint services, string[] service);
    [DllImport("rstrtmgr.dll")]
    static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] ProcessInfo[] info, ref uint reasons);

    [SupportedOSPlatform("windows")]
    static List<string> Holders(List<string> files) {
        // The key buffer must hold 32 characters and a terminator.
        if (RmStartSession(out var session, 0, Guid.NewGuid().ToString("N")) != 0) return new();
        try {
            if (RmRegisterResources(session, (uint)files.Count, files.ToArray(), 0, IntPtr.Zero, 0, null) != 0) return new();
            uint count = 32, reasons = 0;
            var info = new ProcessInfo[count];
            if (RmGetList(session, out _, ref count, info, ref reasons) != 0) return new();
            return info.Take((int)count).Select(i => $"{Name(i)} (PID {i.Pid})").Distinct().ToList();
        } finally { RmEndSession(session); }
    }
    static string Name(ProcessInfo i) {
        if (!string.IsNullOrWhiteSpace(i.AppName)) return i.AppName;
        try {
            using var p = Process.GetProcessById(i.Pid);
            return p.ProcessName;
        } catch { return "a program"; }
    }
}
