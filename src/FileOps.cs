using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace WinmmProxyMaker {
/// <summary>File access that survives short locks from antivirus software or a process that is still exiting.</summary>
static class FileOps {
    const int Attempts = 10;
    static readonly Regex tempName = new Regex(@"\.wpm-[0-9a-f]{32}$", RegexOptions.IgnoreCase);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool MoveFileExW(string source, string target, uint flags);

    /// <summary>Prefix for native calls, which otherwise stop at 260 characters.</summary>
    public static string Extended(string fullPath) {
        if (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal)) return fullPath;
        return fullPath.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + fullPath.Substring(2) : @"\\?\" + fullPath;
    }

    static bool Transient(Exception error) {
        if (error is UnauthorizedAccessException) return true;
        var native = error as Win32Exception;
        int code = native != null ? native.NativeErrorCode : error is IOException ? error.HResult & 0xffff : 0;
        // access denied, sharing violation, lock violation, delete pending, mapped image
        return code == 5 || code == 32 || code == 33 || code == 303 || code == 1224;
    }

    /// <summary>Runs the action, retrying for about five seconds while the file is held by someone else.</summary>
    public static void Retry(string path, Action action) {
        for (int attempt = 1; ; attempt++) {
            Exception failure;
            try { action(); return; }
            catch (IOException e) { failure = e; }
            catch (UnauthorizedAccessException e) { failure = e; }
            catch (Win32Exception e) { failure = e; }
            if (!Transient(failure)) throw new IOException(path + "\n" + failure.Message, failure);
            if (attempt == Attempts) {
                throw new IOException(L.T(
                    "無法存取「" + path + "」。檔案可能正被其他程式或防毒軟體使用，或這個資料夾沒有寫入權限。請關閉相關程式後再試一次。",
                    "Cannot access \"" + path + "\". Another program or antivirus software may be using it, or the folder is not writable. Close that program and try again.")
                    + "\n" + failure.Message, failure);
            }
            Thread.Sleep(Math.Min(800, 25 << attempt));
        }
    }

    public static byte[] Read(string path) {
        byte[] result = null;
        Retry(path, () => {
            using (var file = Open(path)) {
                if (file.Length > 0x7fffffc7) throw new IOException(L.T("檔案超過 2 GB，無法讀取。", "The file is larger than 2 GB and cannot be read."));
                result = new byte[file.Length];
                int done = 0, count;
                while (done < result.Length && (count = file.Read(result, done, result.Length - done)) > 0) done += count;
                if (done < result.Length) Array.Resize(ref result, done);
            }
        });
        return result;
    }

    public static string Hash(string path) {
        string result = null;
        Retry(path, () => { using (var file = Open(path)) result = Hash(file); });
        return result;
    }

    public static string Hash(byte[] bytes) { return Hash(new MemoryStream(bytes)); }

    static string Hash(Stream stream) {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    public static FileStream Open(string path) {
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }

    /// <summary>Replaces the file in one step; a crash leaves either the old or the new content.</summary>
    public static void Write(string path, byte[] bytes) {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp = path + ".wpm-" + Guid.NewGuid().ToString("N");
        try {
            Retry(path, () => {
                using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.WriteThrough)) {
                    file.Write(bytes, 0, bytes.Length);
                    file.Flush(true);
                }
            });
            Retry(path, () => {
                ClearReadOnly(path);
                // MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH
                if (!MoveFileExW(Extended(temp), Extended(path), 1 | 8)) throw new Win32Exception();
            });
        } finally { TryDelete(temp); }
    }

    public static void Delete(string path) {
        Retry(path, () => { ClearReadOnly(path); File.Delete(path); });
    }

    public static bool TryDelete(string path) {
        try { File.Delete(path); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static bool TryDeleteDirectory(string path) {
        try { Directory.Delete(path, true); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static bool IsReadOnly(string path) { return (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0; }

    static void ClearReadOnly(string path) {
        if (File.Exists(path) && IsReadOnly(path)) File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
    }

    /// <summary>Removes the temporary files an interrupted <see cref="Write"/> left in these folders.</summary>
    public static void CleanTemps(IEnumerable<string> directories) {
        foreach (string directory in new HashSet<string>(directories, StringComparer.OrdinalIgnoreCase)) {
            if (!Directory.Exists(directory)) continue;
            foreach (string file in Directory.GetFiles(directory, "*.wpm-*"))
                if (tempName.IsMatch(file)) TryDelete(file);
        }
    }
}

/// <summary>Keeps every path read from a record or package inside the game folder.</summary>
static class PathGuard {
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint size, uint flags);

    public static bool Same(string a, string b) {
        return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsUnder(string root, string path) {
        return path.StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The normalized path, or an exception when it leaves the root by text or through a junction or link.</summary>
    public static string Inside(string root, string path) {
        string full = Normalize(path);
        if (!IsUnder(root, full) || !IsUnder(Resolve(root), Resolve(full))) throw Escape(path);
        return full;
    }

    public static string Child(string root, string relative) {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) throw Escape(relative);
        return Inside(root, Path.Combine(root, relative));
    }

    public static string Normalize(string path) {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) throw Escape(path);
        string full = Path.GetFullPath(path);
        // Device prefixes skip normalization; a second colon addresses an alternate data stream.
        if (full.StartsWith(@"\\?\", StringComparison.Ordinal) || full.StartsWith(@"\\.\", StringComparison.Ordinal) || full.IndexOf(':', 2) >= 0) throw Escape(path);
        return full;
    }

    static Exception Escape(string path) {
        return new InvalidDataException(L.T("紀錄中的路徑超出遊戲資料夾，已停止：", "A recorded path leaves the game folder; stopped: ") + path);
    }

    /// <summary>The real location with junctions, links, short names and substituted drives resolved.</summary>
    public static string Resolve(string path) {
        string rest = "";
        for (string current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current)) {
            // no access rights needed, share everything, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS
            using (var handle = CreateFileW(FileOps.Extended(current), 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero)) {
                if (!handle.IsInvalid) {
                    var buffer = new StringBuilder(32768);
                    // Some RAM-disk drivers have no DOS name to report; the volume device name works for them.
                    if (GetFinalPathNameByHandleW(handle, buffer, 32768, 0) == 0 && GetFinalPathNameByHandleW(handle, buffer, 32768, 2) == 0)
                        throw new Win32Exception();
                    return rest.Length == 0 ? buffer.ToString() : buffer.ToString().TrimEnd('\\') + rest;
                }
                int error = Marshal.GetLastWin32Error();
                if (error != 2 && error != 3) throw new IOException(path + "\n" + new Win32Exception(error).Message);
            }
            rest = "\\" + Path.GetFileName(current) + rest;
        }
        throw new DirectoryNotFoundException(path);
    }
}
}
