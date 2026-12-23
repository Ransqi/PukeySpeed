using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.IO;
using PukeySpeed;

// READ-ONLY real-game probe. Reproduces exactly what PukeySpeed does to find
// and open the game, but never allocates or writes anything in the target.
// Output goes to stdout and to attach-probe.log next to the exe.
static class AttachProbe
{
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int ret);

    static StringBuilder _log = new StringBuilder();
    static void Say(string s) { Console.WriteLine(s); _log.AppendLine(s); }

    static int Main(string[] args)
    {
        int pid = args.Length > 0 ? int.Parse(args[0]) : 0;
        Say("=== PukeySpeed attach-probe (read-only) " + DateTime.Now + " ===");
        Say("self pid=" + Process.GetCurrentProcess().Id + " visible processes=" + Process.GetProcesses().Length);
        Say("self integrity=0x" + NativeMethods.GetCurrentIntegrityRid().ToString("X") +
            " high=" + NativeMethods.IsCurrentProcessHighIntegrity() +
            " elevated=" + NativeMethods.IsCurrentProcessElevated());

        if (pid == 0)
        {
            var t = ProcessFinder.FindTargets(TimingBoost.GameExeName);
            Say("Toolhelp FindTargets: " + t.Count + " (scanned=" + ProcessFinder.LastScannedCount + ")");
            if (t.Count == 0)
            {
                var s = ProcessFinder.FindTargetsByPidScan(TimingBoost.GameExeName);
                Say("PID scan FindTargets: " + s.Count);
                if (s.Count > 0) { pid = s[0].Pid; Say("pid-scan found pid=" + pid + " path=" + s[0].ImagePath); }
            }
            else { pid = t[0].Pid; Say("toolhelp found pid=" + pid); }
        }
        if (pid == 0) { Say("NO GAME PID"); Flush(); return 3; }

        // Target integrity
        IntPtr hq = OpenProcess(0x1000, false, pid);
        if (hq != IntPtr.Zero)
        {
            IntPtr tok;
            if (OpenProcessToken(hq, 0x0008, out tok))
            {
                int elev, rl;
                GetTokenInformation(tok, 20, out elev, 4, out rl);
                Say("target elevated=" + elev);
                CloseHandle(tok);
            }
            CloseHandle(hq);
        }
        else Say("target QUERY_LIMITED denied err=" + Marshal.GetLastWin32Error());

        // Exactly what TimingBoost.Attach requests, with and without SeDebugPrivilege
        uint access = NativeMethods.PROCESS_ACCESS;
        Say("--- OpenProcess(PROCESS_ACCESS=0x" + access.ToString("X") + ") before SeDebug ---");
        IntPtr h = OpenProcess(access, false, pid);
        if (h == IntPtr.Zero) Say("  DENIED err=" + Marshal.GetLastWin32Error()); else { Say("  ok"); CloseHandle(h); }

        bool dbg = NativeMethods.EnableDebugPrivilege();
        Say("EnableDebugPrivilege=" + dbg);
        Say("--- OpenProcess(PROCESS_ACCESS) after SeDebug ---");
        h = OpenProcess(access, false, pid);
        if (h == IntPtr.Zero) Say("  DENIED err=" + Marshal.GetLastWin32Error()); else { Say("  ok"); CloseHandle(h); }

        // Per-level
        Say("--- per-level ---");
        foreach (var kv in new[] { new { n = "QUERY_LIMITED", a = 0x1000u }, new { n = "QUERY", a = 0x0400u }, new { n = "VM_READ", a = 0x0010u }, new { n = "VM_WRITE", a = 0x0020u }, new { n = "VM_OP", a = 0x0008u } })
        {
            IntPtr hh = OpenProcess(kv.a, false, pid);
            Say("  " + kv.n + ": " + (hh == IntPtr.Zero ? "DENIED err=" + Marshal.GetLastWin32Error() : "ok"));
            if (hh != IntPtr.Zero) CloseHandle(hh);
        }

        Flush();
        return 0;
    }

    static void Flush()
    {
        try { File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "attach-probe.log"), _log.ToString()); } catch { }
    }
}
