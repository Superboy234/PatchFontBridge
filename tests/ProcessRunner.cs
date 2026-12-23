// Compiled by common.ps1 under both Windows PowerShell 5.1 and PowerShell 7: C# 5 only, ASCII only.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace PatchFontBridgeTests {
public sealed class ProcessResult {
    public int ExitCode;
    public bool TimedOut;
    public string Output;
    public double Seconds;
}

/// <summary>
/// Runs a program with a time limit and keeps everything it prints. PowerShell's own redirection turns
/// stderr into terminating errors in 5.1 and decodes with the system code page, which loses the messages.
/// </summary>
public static class ProcessRunner {
    /// <param name="echo">Also print each line at once, for scripts that run for minutes.</param>
    public static ProcessResult Run(string file, string[] arguments, string directory, int timeoutSeconds, int oemCodePage, bool newConsole, bool echo) {
        var commandLine = new StringBuilder();
        foreach (string argument in arguments) { if (commandLine.Length > 0) commandLine.Append(' '); Quote(commandLine, argument); }
        var start = new ProcessStartInfo(file, commandLine.ToString()) {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            CreateNoWindow = newConsole, WorkingDirectory = directory
        };
        var clock = Stopwatch.StartNew();
        IntPtr job = CreateKillOnCloseJob();
        try {
            using (var process = Process.Start(start)) {
                AssignProcessToJobObject(job, process.Handle);
                var lines = new BlockingCollection<string>();
                int open = 2;
                Action<Stream> pump = stream => {
                    try { ReadLines(stream, oemCodePage, lines); }
                    catch (IOException) { }
                    catch (ObjectDisposedException) { }
                    if (Interlocked.Decrement(ref open) == 0) lines.CompleteAdding();
                };
                Stream stdout = process.StandardOutput.BaseStream, stderr = process.StandardError.BaseStream;
                new Thread(() => pump(stdout)) { IsBackground = true }.Start();
                new Thread(() => pump(stderr)) { IsBackground = true }.Start();

                var text = new StringBuilder();
                var result = new ProcessResult();
                long limit = timeoutSeconds * 1000L, exitedAt = -1;
                while (!lines.IsCompleted) {
                    string line;
                    if (lines.TryTake(out line, 200)) { text.AppendLine(line); if (echo) Console.Out.WriteLine(line); continue; }
                    if (!result.TimedOut && clock.ElapsedMilliseconds > limit) { result.TimedOut = true; TerminateJobObject(job, 1); }
                    // A surviving grandchild can keep the pipes open after the program itself has ended.
                    if (exitedAt < 0 && process.HasExited) exitedAt = clock.ElapsedMilliseconds;
                    if (exitedAt >= 0 && clock.ElapsedMilliseconds - exitedAt > 5000) break;
                }
                process.WaitForExit(10000);
                result.ExitCode = process.HasExited ? process.ExitCode : -1;
                result.Output = text.ToString();
                result.Seconds = clock.Elapsed.TotalSeconds;
                return result;
            }
        } finally { CloseHandle(job); }
    }

    static void ReadLines(Stream stream, int oemCodePage, BlockingCollection<string> lines) {
        var line = new List<byte>(); var buffer = new byte[4096]; int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            for (int i = 0; i < read; i++) {
                if (buffer[i] != (byte)'\n') { line.Add(buffer[i]); continue; }
                lines.Add(Decode(line, oemCodePage)); line.Clear();
            }
        if (line.Count > 0) lines.Add(Decode(line, oemCodePage));
    }

    static string Decode(List<byte> line, int oemCodePage) {
        byte[] bytes = line.ToArray();
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { text = Encoding.GetEncoding(oemCodePage).GetString(bytes); }
        return text.TrimEnd('\r').TrimStart('\ufeff');
    }

    // The inverse of CommandLineToArgvW.
    static void Quote(StringBuilder line, string argument) {
        if (argument.Length > 0 && argument.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) { line.Append(argument); return; }
        line.Append('"');
        int slashes = 0;
        foreach (char c in argument) {
            if (c == '\\') { slashes++; continue; }
            line.Append('\\', c == '"' ? slashes * 2 + 1 : slashes).Append(c);
            slashes = 0;
        }
        line.Append('\\', slashes * 2).Append('"');
    }

    // Everything a test starts ends with the test, even when it hangs or the tests are interrupted.
    static IntPtr CreateKillOnCloseJob() {
        IntPtr job = CreateJobObjectW(IntPtr.Zero, null);
        if (job == IntPtr.Zero) throw new Win32Exception();
        int size = IntPtr.Size == 8 ? 144 : 112;
        IntPtr limits = Marshal.AllocHGlobal(size);
        try {
            for (int i = 0; i < size; i++) Marshal.WriteByte(limits, i, 0);
            Marshal.WriteInt32(limits, 16, 0x2000); // BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (!SetInformationJobObject(job, 9, limits, size)) throw new Win32Exception();
        } finally { Marshal.FreeHGlobal(limits); }
        return job;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateJobObjectW(IntPtr security, string name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int kind, IntPtr value, int size);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool TerminateJobObject(IntPtr job, uint exitCode);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr handle);
}
}
