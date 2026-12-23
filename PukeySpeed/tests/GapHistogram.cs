using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using PukeySpeed;

// READ-ONLY: records the distribution of LastReal gaps (how long the game goes
// between QPC calls). A game that "stutters" shows a few very long gaps among
// many short ones. Run at 1x and at N x to compare.
static class GapHistogram
{
    [DllImport("kernel32.dll")] static extern bool QueryPerformanceFrequency(out long f);

    static void Main(string[] args)
    {
        int seconds = args.Length > 0 ? int.Parse(args[0]) : 30;
        var t = ProcessFinder.FindTargets(TimingBoost.GameExeName);
        if (t.Count == 0) t = ProcessFinder.FindTargetsByPidScan(TimingBoost.GameExeName);
        IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_ACCESS, false, t[0].Pid);
        long freq; QueryPerformanceFrequency(out freq);
        ulong dp;
        using (var mem = new RemoteMemory(h, false))
        {
            IntPtr[] modules = new IntPtr[1024]; int needed;
            NativeMethods.EnumProcessModulesEx(h, modules, modules.Length * IntPtr.Size, out needed, NativeMethods.LIST_MODULES_ALL);
            NativeMethods.MODULEINFO i0; NativeMethods.GetModuleInformation(h, modules[0], out i0, Marshal.SizeOf(typeof(NativeMethods.MODULEINFO)));
            var imp = PeImportResolver.FindQpcImport(mem, (ulong)i0.BaseOfDll.ToInt64());
            dp = HookLayout.GetU64(mem.Read(imp.CurrentValue - (ulong)HookLayout.StubOffset, HookLayout.HeaderSize), HookLayout.HeaderOffDataPage);
        }

        // Sample as fast as reasonable; track when LastReal changes.
        var gaps = new List<double>();
        long lastReal = 0; long lastChangeWall = Stopwatch.GetTimestamp();
        double storedF = 1;
        var sw = Stopwatch.StartNew();
        using (var mem = new RemoteMemory(h, false))
        {
            while (sw.Elapsed.TotalSeconds < seconds)
            {
                var s = HookLayout.ParseControl(mem.Read(dp, HookLayout.DataSize));
                storedF = s.Factor;
                if (s.LastReal != lastReal && lastReal != 0)
                {
                    long nowWall = Stopwatch.GetTimestamp();
                    double gapMs = (double)(nowWall - lastChangeWall) / Stopwatch.Frequency * 1000;
                    gaps.Add(gapMs);
                    lastChangeWall = nowWall;
                }
                if (s.LastReal != lastReal) lastReal = s.LastReal;
                Thread.Sleep(5);
            }
        }
        NativeMethods.CloseHandle(h);

        Console.WriteLine("samples=" + gaps.Count + "  stored factor=" + storedF);
        var buckets = new SortedDictionary<int, int>();
        int[] edges = { 10, 25, 50, 100, 250, 500, 1000, 2000, 5000, int.MaxValue };
        foreach (var g in gaps)
        {
            foreach (var e in edges) { if (g < e) { int k = Array.IndexOf(edges, e); buckets[k] = (buckets.TryGetValue(k, out var c) ? c : 0) + 1; break; } }
        }
        string[] names = { "<10ms", "10-25", "25-50", "50-100", "100-250", "250-500", "500ms-1s", "1-2s", "2-5s", ">5s" };
        for (int i = 0; i < names.Length; i++)
            if (buckets.TryGetValue(i, out var n))
                Console.WriteLine(names[i].PadLeft(10) + " : " + new string('#', Math.Min(60, n * 60 / Math.Max(1, gaps.Count))) + " " + n);
        var big = gaps.FindAll(g => g > 500);
        Console.WriteLine("gaps > 500ms: " + big.Count + (big.Count > 0 ? "  -> " + string.Join(", ", big.ConvertAll(g => g.ToString("F0") + "ms")) : ""));
    }
}
