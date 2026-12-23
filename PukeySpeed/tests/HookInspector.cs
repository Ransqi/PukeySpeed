using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using PukeySpeed;

// READ-ONLY: inspects what is currently hooked into the game's QPC import.
static class HookInspector
{
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern int VirtualQueryEx(IntPtr h, IntPtr addr, out MEMORY_BASIC_INFORMATION mbi, int len);

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORY_BASIC_INFORMATION
    {
        public IntPtr BaseAddress;
        public IntPtr AllocationBase;
        public uint AllocationProtect;
        public IntPtr RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    static void Main(string[] args)
    {
        var log = new System.Text.StringBuilder();
        Action<string> say = s => { Console.WriteLine(s); log.AppendLine(s); };
        say("=== PukeySpeed hook inspector (read-only) " + DateTime.Now + " ===");

        var t = ProcessFinder.FindTargets(TimingBoost.GameExeName);
        if (t.Count == 0) t = ProcessFinder.FindTargetsByPidScan(TimingBoost.GameExeName);
        if (t.Count == 0) { say("NO GAME"); File.WriteAllText("hook-inspector.log", log.ToString()); return; }
        int pid = t[0].Pid;
        say("pid=" + pid);

        IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_ACCESS, false, pid);
        if (h == IntPtr.Zero) { say("OpenProcess DENIED err=" + Marshal.GetLastWin32Error()); return; }
        say("opened");

        using (var mem = new RemoteMemory(h, false))
        {
            IntPtr[] modules = new IntPtr[1024]; int needed;
            NativeMethods.EnumProcessModulesEx(h, modules, modules.Length * IntPtr.Size, out needed, NativeMethods.LIST_MODULES_ALL);
            int count = needed / IntPtr.Size;
            NativeMethods.MODULEINFO info0;
            NativeMethods.GetModuleInformation(h, modules[0], out info0, Marshal.SizeOf(typeof(NativeMethods.MODULEINFO)));
            ulong mainBase = (ulong)info0.BaseOfDll.ToInt64();

            ImportTarget imp = PeImportResolver.FindQpcImport(mem, mainBase);
            ulong cur = imp.CurrentValue;
            say("QPC IAT slot=0x" + imp.IatSlot.ToString("X") + " -> 0x" + cur.ToString("X"));

            // Is it our own stub? Check page header magic at cur - StubOffset
            ulong page = cur - (ulong)HookLayout.StubOffset;
            say("candidate page=0x" + page.ToString("X") + " (StubOffset=0x" + ((ulong)HookLayout.StubOffset).ToString("X") + ")");
            try
            {
                byte[] hdr = mem.Read(page, HookLayout.HeaderSize);
                ulong magic = HookLayout.GetU64(hdr, 0);
                say("header magic=0x" + magic.ToString("X") + " expected=0x" + HookLayout.CodeMagic.ToString("X") + " match=" + (magic == HookLayout.CodeMagic));
                if (magic == HookLayout.CodeMagic)
                {
                    say("  version=" + HookLayout.GetU32(hdr, HookLayout.HeaderOffVersion) + " expected=" + HookLayout.Version);
                    say("  headerSize=" + HookLayout.GetU32(hdr, HookLayout.HeaderOffHeaderSize) + " expected=" + HookLayout.HeaderSize);
                    say("  originalQpc=0x" + HookLayout.GetU64(hdr, HookLayout.HeaderOffOriginalQpc).ToString("X"));
                    say("  dataPage=0x" + HookLayout.GetU64(hdr, HookLayout.HeaderOffDataPage).ToString("X"));
                    say("  stubEntry=0x" + HookLayout.GetU64(hdr, HookLayout.HeaderOffStubEntry).ToString("X") + " (IAT points to 0x" + cur.ToString("X") + ")");
                    ulong dp = HookLayout.GetU64(hdr, HookLayout.HeaderOffDataPage);
                    byte[] data = mem.Read(dp, HookLayout.DataSize);
                    var cs = HookLayout.ParseControl(data);
                    say("  control: factor=" + cs.Factor + " activeIndex=" + cs.ActiveFactorIndex);
                }
            }
            catch (Exception ex) { say("header read failed: " + ex.Message); }

            // Dump first 64 bytes at the hook target
            try
            {
                byte[] code = mem.Read(cur, 64);
                var hex = new System.Text.StringBuilder();
                for (int i = 0; i < code.Length; i++) hex.Append(code[i].ToString("X2")).Append(i % 16 == 15 ? "\n    " : " ");
                say("code @ hook target:\n    " + hex);
            }
            catch (Exception ex) { say("code read failed: " + ex.Message); }

            // Memory region info: who allocated it? Type 0x20000=private, 0x1000000=image, 0x40000=mapped
            MEMORY_BASIC_INFORMATION mbi;
            if (VirtualQueryEx(h, (IntPtr)cur, out mbi, Marshal.SizeOf(typeof(MEMORY_BASIC_INFORMATION))) != 0)
            {
                say("region: base=0x" + mbi.BaseAddress.ToInt64().ToString("X") + " allocBase=0x" + mbi.AllocationBase.ToInt64().ToString("X") +
                    " size=0x" + mbi.RegionSize.ToInt64().ToString("X") + " type=0x" + mbi.Type.ToString("X") +
                    " (private=0x20000 image=0x1000000 mapped=0x40000) protect=0x" + mbi.Protect.ToString("X"));
            }
        }
        NativeMethods.CloseHandle(h);
        say("=== done ===");
        File.WriteAllText("hook-inspector.log", log.ToString());
    }
}
