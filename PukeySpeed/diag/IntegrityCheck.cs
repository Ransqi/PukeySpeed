using System;
using PukeySpeed;

static class IntegrityCheck
{
    static void Main()
    {
        Console.WriteLine("self rid=0x" + NativeMethods.GetCurrentIntegrityRid().ToString("X") +
            " high=" + NativeMethods.IsCurrentProcessHighIntegrity());
        var t = ProcessFinder.FindTargets(TimingBoost.GameExeName);
        if (t.Count == 0) t = ProcessFinder.FindTargetsByPidScan(TimingBoost.GameExeName);
        foreach (var g in t)
        {
            Console.WriteLine("game pid=" + g.Pid + " rid=0x" + NativeMethods.GetProcessIntegrityRid(g.Pid).ToString("X"));
        }
    }
}
