using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using PukeySpeed;

// READ-ONLY watchdog monitor. Polls the stub's data page every 100ms and
// logs (a) heartbeat age, (b) effective factor from LastVirtual/LastReal deltas.
// If the game "stutters" because the stub fell back to 1x for a heartbeat
// gap, this will catch the exact moment and the gap size.
static class WatchdogMonitor
{
    [DllImport("kernel32.dll")] static extern bool QueryPerformanceCounter(out long v);
    [DllImport("kernel32.dll")] static extern bool QueryPerformanceFrequency(out long f);

    static void Main(string[] args)
    {
        int seconds = args.Length > 0 ? int.Parse(args[0]) : 60;
        var t = ProcessFinder.FindTargets(TimingBoost.GameExeName);
        if (t.Count == 0) t = ProcessFinder.FindTargetsByPidScan(TimingBoost.GameExeName);
        if (t.Count == 0) { Console.WriteLine("game not running"); return; }
        IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_ACCESS, false, t[0].Pid);
        if (h == IntPtr.Zero) { Console.WriteLine("denied"); return; }
        long freq; QueryPerformanceFrequency(out freq);

        ulong dp;
        using (var mem = new RemoteMemory(h, false))
        {
            IntPtr[] modules = new IntPtr[1024]; int needed;
            NativeMethods.EnumProcessModulesEx(h, modules, modules.Length * IntPtr.Size, out needed, NativeMethods.LIST_MODULES_ALL);
            NativeMethods.MODULEINFO i0; NativeMethods.GetModuleInformation(h, modules[0], out i0, Marshal.SizeOf(typeof(NativeMethods.MODULEINFO)));
            var imp = PeImportResolver.FindQpcImport(mem, (ulong)i0.BaseOfDll.ToInt64());
            byte[] hdr = mem.Read(imp.CurrentValue - (ulong)HookLayout.StubOffset, HookLayout.HeaderSize);
            if (HookLayout.GetU64(hdr, 0) != HookLayout.CodeMagic) { Console.WriteLine("no stub"); return; }
            dp = HookLayout.GetU64(hdr, HookLayout.HeaderOffDataPage);
        }

        Console.WriteLine("monitoring " + seconds + "s, sampling every 100ms. Press Ctrl+C to stop.");
        Console.WriteLine("time(s)  hbAge(s)  storedF  windowRate  lastRealGap(ms)");
        var sw = Stopwatch.StartNew();
        ControlState prev = null; long prevWall = 0;
        double maxHbAge = 0; int fallbackEvents = 0; double maxRealGap = 0; double minRate = 99;
        using (var mem = new RemoteMemory(h, false))
        {
            while (sw.Elapsed.TotalSeconds < seconds)
            {
                ControlState s; long now; QueryPerformanceCounter(out now);
                try { s = HookLayout.ParseControl(mem.Read(dp, HookLayout.DataSize)); }
                catch { Console.WriteLine("read failed"); break; }
                double hbAge = (double)(now - s.Heartbeat) / freq;
                double rate = 0, realGapMs = 0;
                if (prev != null)
                {
                    double dR = (double)(s.LastReal - prev.LastReal);
                    double dV = s.LastVirtual - prev.LastVirtual;
                    rate = dR > 0 ? dV / dR : 0;
                    realGapMs = dR / freq * 1000;
                }
                if (hbAge > maxHbAge) maxHbAge = hbAge;
                if (prev != null && s.Factor > 1.05 && rate > 0.05 && rate < s.Factor * 0.8) fallbackEvents++;
                if (realGapMs > maxRealGap) maxRealGap = realGapMs;
                if (prev != null && rate > 0.05 && rate < minRate) minRate = rate;
                // Print only interesting samples (heartbeat getting old, or rate off)
                if (hbAge > 1.0 || (prev != null && s.Factor > 1.05 && rate > 0.05 && Math.Abs(rate - s.Factor) > 0.3))
                    Console.WriteLine(sw.Elapsed.TotalSeconds.ToString("F1").PadLeft(6) + "  " + hbAge.ToString("F2").PadLeft(8) + "  " + s.Factor.ToString("F1").PadLeft(7) + "  " + rate.ToString("F3").PadLeft(10) + "  " + realGapMs.ToString("F0").PadLeft(8) + "   <-- ANOMALY");
                prev = s; prevWall = now;
                Thread.Sleep(100);
            }
        }
        Console.WriteLine("=== summary ===");
        Console.WriteLine("max heartbeat age = " + maxHbAge.ToString("F2") + " s  (watchdog trips at " + ((double)prev.StaleThreshold / freq).ToString("F1") + " s)");
        Console.WriteLine("fallback-rate samples = " + fallbackEvents);
        Console.WriteLine("min window rate = " + minRate.ToString("F3") + "x");
        Console.WriteLine("max LastReal gap = " + maxRealGap.ToString("F0") + " ms");
        NativeMethods.CloseHandle(h);
    }
}
