using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using PukeySpeed;

// READ-ONLY rate measurement. Reads LastReal/LastVirtual from the stub's data
// page twice, 2 seconds apart, and derives the effective factor the game's
// clock is actually running at: (dVirtual / dReal).
static class RateProbe
{
    [DllImport("kernel32.dll")] static extern bool QueryPerformanceCounter(out long v);
    [DllImport("kernel32.dll")] static extern bool QueryPerformanceFrequency(out long f);

    static ControlState Read(IntPtr h, out RemoteMemory mem, ulong dataPage)
    {
        mem = new RemoteMemory(h, false);
        return HookLayout.ParseControl(mem.Read(dataPage, HookLayout.DataSize));
    }

    static void Main()
    {
        var t = ProcessFinder.FindTargets(TimingBoost.GameExeName);
        if (t.Count == 0) t = ProcessFinder.FindTargetsByPidScan(TimingBoost.GameExeName);
        if (t.Count == 0) { Console.WriteLine("game not running"); return; }
        IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_ACCESS, false, t[0].Pid);
        if (h == IntPtr.Zero) { Console.WriteLine("denied"); return; }

        ulong dataPage;
        using (var mem = new RemoteMemory(h, false))
        {
            IntPtr[] modules = new IntPtr[1024]; int needed;
            NativeMethods.EnumProcessModulesEx(h, modules, modules.Length * IntPtr.Size, out needed, NativeMethods.LIST_MODULES_ALL);
            NativeMethods.MODULEINFO i0; NativeMethods.GetModuleInformation(h, modules[0], out i0, Marshal.SizeOf(typeof(NativeMethods.MODULEINFO)));
            var imp = PeImportResolver.FindQpcImport(mem, (ulong)i0.BaseOfDll.ToInt64());
            byte[] hdr = mem.Read(imp.CurrentValue - (ulong)HookLayout.StubOffset, HookLayout.HeaderSize);
            dataPage = HookLayout.GetU64(hdr, HookLayout.HeaderOffDataPage);
        }

        long freq; QueryPerformanceFrequency(out freq);
        RemoteMemory m1, m2;
        ControlState a, b;
        using (m1 = new RemoteMemory(h, false)) a = HookLayout.ParseControl(m1.Read(dataPage, HookLayout.DataSize));
        Thread.Sleep(2000);
        using (m2 = new RemoteMemory(h, false)) b = HookLayout.ParseControl(m2.Read(dataPage, HookLayout.DataSize));

        // Both LastReal and LastVirtual are QPC ticks (LastVirtual is stored as
        // a double but holds tick counts). The ratio is the effective factor.
        double dRealTicks = (double)(b.LastReal - a.LastReal);
        double dVirtTicks = b.LastVirtual - a.LastVirtual;
        Console.WriteLine("stored factor=" + b.Factor);
        Console.WriteLine("LastReal advanced  " + (dRealTicks / freq).ToString("F3") + " s over 2 s wall");
        Console.WriteLine("LastVirtual advanced " + (dVirtTicks / freq).ToString("F3") + " s (virtual)");
        if (dRealTicks > freq * 0.05)
            Console.WriteLine("EFFECTIVE clock rate = " + (dVirtTicks / dRealTicks).ToString("F3") + "x");
        else
            Console.WriteLine("LastReal not moving: game is not calling QPC (paused/minimized)");
        NativeMethods.CloseHandle(h);
    }
}
