using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using PukeySpeed;

// READ-ONLY end-to-end check: runs everything TimingBoost.Attach does up to
// (but not including) the first write. Verifies module enumeration and QPC
// import resolution against the real game. Never allocates or writes.
static class ConnectProbe
{
    static void Main(string[] args)
    {
        var log = new System.Text.StringBuilder();
        Action<string> say = s => { Console.WriteLine(s); log.AppendLine(s); };
        say("=== PukeySpeed connect-probe (read-only) " + DateTime.Now + " ===");
        say("visible=" + Process.GetProcesses().Length);

        var t = ProcessFinder.FindTargets(TimingBoost.GameExeName);
        if (t.Count == 0) t = ProcessFinder.FindTargetsByPidScan(TimingBoost.GameExeName);
        if (t.Count == 0) { say("NO GAME"); File.WriteAllText("connect-probe.log", log.ToString()); return; }
        int pid = t[0].Pid;
        say("pid=" + pid);

        IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_ACCESS, false, pid);
        if (h == IntPtr.Zero) { say("OpenProcess DENIED err=" + Marshal.GetLastWin32Error()); File.WriteAllText("connect-probe.log", log.ToString()); return; }
        say("OpenProcess(PROCESS_ACCESS) ok");

        using (var mem = new RemoteMemory(h, false))
        {
            // Enumerate modules the same way TimingBoost.GetModules does
            IntPtr[] modules = new IntPtr[1024];
            int needed;
            if (!NativeMethods.EnumProcessModulesEx(h, modules, modules.Length * IntPtr.Size, out needed, NativeMethods.LIST_MODULES_ALL))
            {
                say("EnumProcessModulesEx FAILED err=" + Marshal.GetLastWin32Error());
            }
            else
            {
                int count = needed / IntPtr.Size;
                say("modules=" + count);
                var sb = new System.Text.StringBuilder(260);
                ulong mainBase = 0, imageSize = 0;
                for (int i = 0; i < count; i++)
                {
                    NativeMethods.MODULEINFO info;
                    if (!NativeMethods.GetModuleInformation(h, modules[i], out info, Marshal.SizeOf(typeof(NativeMethods.MODULEINFO)))) continue;
                    if (i == 0) { mainBase = (ulong)info.BaseOfDll.ToInt64(); imageSize = info.SizeOfImage; }
                    sb.Length = 0;
                    if (NativeMethods.GetModuleBaseNameW(h, modules[i], sb, sb.Capacity) > 0)
                    {
                        string n = sb.ToString();
                        if (n.Equals("kernel32.dll", StringComparison.OrdinalIgnoreCase) || n.Equals("ntdll.dll", StringComparison.OrdinalIgnoreCase) || n.Equals("kernelbase.dll", StringComparison.OrdinalIgnoreCase))
                            say("  clock module " + n + " base=0x" + ((ulong)info.BaseOfDll.ToInt64()).ToString("X") + " size=0x" + info.SizeOfImage.ToString("X"));
                    }
                }
                say("mainBase=0x" + mainBase.ToString("X") + " imageSize=0x" + imageSize.ToString("X"));

                // Resolve the QPC import exactly like Attach does
                try
                {
                    ImportTarget imp = PeImportResolver.FindQpcImport(mem, mainBase);
                    say("QPC IAT slot=0x" + imp.IatSlot.ToString("X") + " current=0x" + imp.CurrentValue.ToString("X"));
                    // Is the current value inside a known clock module (not already hooked)?
                    bool inClock = false;
                    for (int i = 0; i < count; i++)
                    {
                        NativeMethods.MODULEINFO info;
                        if (!NativeMethods.GetModuleInformation(h, modules[i], out info, Marshal.SizeOf(typeof(NativeMethods.MODULEINFO)))) continue;
                        sb.Length = 0;
                        if (NativeMethods.GetModuleBaseNameW(h, modules[i], sb, sb.Capacity) <= 0) continue;
                        string n = sb.ToString();
                        if (!(n.Equals("kernel32.dll", StringComparison.OrdinalIgnoreCase) || n.Equals("ntdll.dll", StringComparison.OrdinalIgnoreCase) || n.Equals("kernelbase.dll", StringComparison.OrdinalIgnoreCase))) continue;
                        ulong s = (ulong)info.BaseOfDll.ToInt64(), e = s + info.SizeOfImage;
                        if (imp.CurrentValue >= s && imp.CurrentValue < e) inClock = true;
                    }
                    say("QPC target inside clock module=" + inClock + (inClock ? "  (=> NOT hooked by anyone, clean attach expected)" : "  (=> already chained, adopt path)"));
                }
                catch (Exception ex)
                {
                    say("FindQpcImport FAILED: " + ex.Message);
                }
            }
        }
        NativeMethods.CloseHandle(h);
        say("=== done (nothing was written) ===");
        File.WriteAllText("connect-probe.log", log.ToString());
    }
}
