using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using PukeySpeed;

// ONE-SHOT RECOVERY: finds an orphaned PukeySpeed stub in the game and writes
// factor=1.0 into its data page. This is the exact write TimingBoost.Dispose
// performs. Does not touch the IAT or free anything.
static class ForceOneX
{
    static void Main(string[] args)
    {
        var t = ProcessFinder.FindTargets(TimingBoost.GameExeName);
        if (t.Count == 0) t = ProcessFinder.FindTargetsByPidScan(TimingBoost.GameExeName);
        if (t.Count == 0) { Console.WriteLine("game not running"); return; }
        int pid = t[0].Pid;
        Console.WriteLine("game pid=" + pid);

        IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_ACCESS, false, pid);
        if (h == IntPtr.Zero) { Console.WriteLine("OpenProcess denied err=" + Marshal.GetLastWin32Error()); return; }

        using (var mem = new RemoteMemory(h, false))
        {
            IntPtr[] modules = new IntPtr[1024]; int needed;
            NativeMethods.EnumProcessModulesEx(h, modules, modules.Length * IntPtr.Size, out needed, NativeMethods.LIST_MODULES_ALL);
            NativeMethods.MODULEINFO info0;
            NativeMethods.GetModuleInformation(h, modules[0], out info0, Marshal.SizeOf(typeof(NativeMethods.MODULEINFO)));
            ulong mainBase = (ulong)info0.BaseOfDll.ToInt64();

            ImportTarget imp = PeImportResolver.FindQpcImport(mem, mainBase);
            ulong cur = imp.CurrentValue;
            Console.WriteLine("QPC IAT -> 0x" + cur.ToString("X"));
            ulong page = cur - (ulong)HookLayout.StubOffset;
            byte[] hdr = mem.Read(page, HookLayout.HeaderSize);
            if (HookLayout.GetU64(hdr, 0) != HookLayout.CodeMagic)
            {
                Console.WriteLine("not a PukeySpeed stub; nothing to do");
                return;
            }
            ulong dp = HookLayout.GetU64(hdr, HookLayout.HeaderOffDataPage);
            byte[] data = mem.Read(dp, HookLayout.DataSize);
            var cs = HookLayout.ParseControl(data);
            Console.WriteLine("before: factor=" + cs.Factor + " activeIndex=" + cs.ActiveFactorIndex);

            // Same double-buffered factor swap TimingBoost.ApplyFactorLocked uses.
            uint newIndex = cs.ActiveFactorIndex == 0 ? 1U : 0U;
            int off = newIndex == 0 ? HookLayout.DataOffFactor0 : HookLayout.DataOffFactor1;
            mem.Write(dp + (ulong)off, BitConverter.GetBytes(1.0));
            mem.WriteU32(dp + HookLayout.DataOffActiveFactorIndex, newIndex);

            byte[] verify = mem.Read(dp, HookLayout.DataSize);
            var after = HookLayout.ParseControl(verify);
            Console.WriteLine("after:  factor=" + after.Factor + " activeIndex=" + after.ActiveFactorIndex);
            Console.WriteLine(after.Factor == 1.0 ? "OK - game is back to 1x" : "FAILED");
        }
        NativeMethods.CloseHandle(h);
    }
}
