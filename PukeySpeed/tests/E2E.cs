using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using PukeySpeed;

// Full end-to-end on the real game using the production TimingBoost class:
// attach (adopts the existing stub), 2x for 3 s, measure, back to 1x, dispose.
// Exactly what the GUI does when the user presses F6, F8, F6, then closes.
static class E2E
{
    static void Main()
    {
        var t = ProcessFinder.FindTargets(TimingBoost.GameExeName);
        if (t.Count == 0) t = ProcessFinder.FindTargetsByPidScan(TimingBoost.GameExeName);
        if (t.Count == 0) { Console.WriteLine("game not running"); return; }
        int pid = t[0].Pid;
        Console.WriteLine("game pid=" + pid + "  self high=" + NativeMethods.IsCurrentProcessHighIntegrity());

        var boost = new TimingBoost();
        try
        {
            boost.Attach(pid);
            Console.WriteLine("ATTACHED  adopted=" + boost.WasAdopted + "  applied=" + boost.AppliedFactor);

            // Measure at 1x
            double r1 = Measure(boost, 1500);
            Console.WriteLine("rate at 1x: " + r1.ToString("F3") + "x");

            boost.SetFactor(2.0);
            Console.WriteLine("SET 2x  applied=" + boost.AppliedFactor);
            double r2 = Measure(boost, 3000);
            Console.WriteLine("rate at 2x: " + r2.ToString("F3") + "x");

            boost.SetFactor(1.0);
            Console.WriteLine("SET 1x  applied=" + boost.AppliedFactor);
            double r3 = Measure(boost, 1500);
            Console.WriteLine("rate back at 1x: " + r3.ToString("F3") + "x");
        }
        finally
        {
            boost.Dispose();
        }
        Console.WriteLine("DISPOSED (game left at 1x)");
    }

    // Reads LastReal/LastVirtual twice while sending heartbeats; ratio = effective rate.
    static double Measure(TimingBoost b, int ms)
    {
        // TimingBoost doesn't expose the data page, so re-read it the same way
        // the inspector does. Attach succeeded, so the IAT points at our stub.
        var t = ProcessFinder.FindTargets(TimingBoost.GameExeName);
        if (t.Count == 0) t = ProcessFinder.FindTargetsByPidScan(TimingBoost.GameExeName);
        IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_ACCESS, false, t[0].Pid);
        ulong dp;
        using (var mem = new RemoteMemory(h, false))
        {
            IntPtr[] modules = new IntPtr[1024]; int needed;
            NativeMethods.EnumProcessModulesEx(h, modules, modules.Length * IntPtr.Size, out needed, NativeMethods.LIST_MODULES_ALL);
            NativeMethods.MODULEINFO i0; NativeMethods.GetModuleInformation(h, modules[0], out i0, Marshal.SizeOf(typeof(NativeMethods.MODULEINFO)));
            var imp = PeImportResolver.FindQpcImport(mem, (ulong)i0.BaseOfDll.ToInt64());
            dp = HookLayout.GetU64(mem.Read(imp.CurrentValue - (ulong)HookLayout.StubOffset, HookLayout.HeaderSize), HookLayout.HeaderOffDataPage);
        }

        ControlState a, bb;
        using (var m = new RemoteMemory(h, false)) a = HookLayout.ParseControl(m.Read(dp, HookLayout.DataSize));
        int steps = ms / 500;
        for (int i = 0; i < steps; i++) { Thread.Sleep(500); b.UpdateHeartbeat(); }
        using (var m = new RemoteMemory(h, false)) bb = HookLayout.ParseControl(m.Read(dp, HookLayout.DataSize));
        NativeMethods.CloseHandle(h);
        double dR = (double)(bb.LastReal - a.LastReal);
        double dV = bb.LastVirtual - a.LastVirtual;
        return dR > 0 ? dV / dR : 0;
    }
}
