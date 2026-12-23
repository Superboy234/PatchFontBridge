using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace WinmmProxyMaker {
static class ProcessCheck {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessEntry {
        public int Size, Usage, Id;
        public IntPtr Heap;
        public int Module, Threads, Parent, Priority, Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr CreateToolhelp32Snapshot(uint flags, int process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry entry);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll")]
    static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    /// <summary>
    /// Throws, naming the program, when anything in the game's folder is running. Processes may start and exit
    /// at any point in here; Process.MainModule, for one, fails with a NullReferenceException when they do.
    /// </summary>
    public static void EnsureStopped(string game) {
        string running = Running(game);
        if (running != null)
            throw new InvalidOperationException(L.T("請先關閉遊戲資料夾中正在執行的程式：", "Close this program from the game folder first: ") + running);
    }

    static string Running(string game) {
        string folder = Path.GetDirectoryName(Path.GetFullPath(game));
        if (!Directory.Exists(folder)) return null;
        string resolved = PathGuard.Resolve(folder);
        int self = Process.GetCurrentProcess().Id;
        // Only a process named like a file in this folder can match, so the others need no handle.
        var inFolder = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        IntPtr snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot == new IntPtr(-1)) throw new Win32Exception();
        try {
            var entry = new ProcessEntry { Size = Marshal.SizeOf(typeof(ProcessEntry)) };
            for (bool more = Process32FirstW(snapshot, ref entry); more; more = Process32NextW(snapshot, ref entry)) {
                if (entry.Id == self || entry.Id == 0) continue;
                bool present;
                if (!inFolder.TryGetValue(entry.Name, out present))
                    inFolder[entry.Name] = present = File.Exists(Path.Combine(folder, entry.Name));
                if (present && RunsFrom(entry, folder, resolved, game)) return entry.Name + " (PID " + entry.Id + ")";
            }
        } finally { CloseHandle(snapshot); }
        return null;
    }

    static bool RunsFrom(ProcessEntry entry, string folder, string resolved, string game) {
        IntPtr process = OpenProcess(0x1000, false, entry.Id); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process == IntPtr.Zero) {
            // The path of a protected or other user's process is hidden; trust the name of the game itself.
            return Marshal.GetLastWin32Error() == 5 && string.Equals(entry.Name, Path.GetFileName(game), StringComparison.OrdinalIgnoreCase);
        }
        try {
            int code, size = 32768;
            if (GetExitCodeProcess(process, out code) && code != 259) return false; // exited, only handles remain
            var path = new StringBuilder(size);
            if (!QueryFullProcessImageNameW(process, 0, path, ref size)) return false;
            string image = Path.GetDirectoryName(path.ToString());
            if (image == null) return false;
            return string.Equals(image, folder, StringComparison.OrdinalIgnoreCase)
                || string.Equals(PathGuard.Resolve(image), resolved, StringComparison.OrdinalIgnoreCase);
        } catch (IOException) { return false; } // a folder we cannot open is not the game's
        catch (Win32Exception) { return false; }
        finally { CloseHandle(process); }
    }
}
}
