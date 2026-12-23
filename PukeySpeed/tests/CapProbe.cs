using System;
using System.Management;
using System.Runtime.InteropServices;
using PukeySpeed;

namespace PukeySpeedTests
{
    /// <summary>
    /// Capability probe: finds the real game through WMI (Toolhelp may be
    /// filtered by anti-cheat drivers), then checks which process-access
    /// rights an unsigned controller can actually obtain. Never closes the
    /// game and never installs the hook.
    /// </summary>
    internal static class CapProbe
    {
        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool EnumProcessModulesEx(IntPtr process, IntPtr[] modules, int size, out int needed, uint filter);

        [DllImport("psapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern uint GetModuleFileNameExW(IntPtr process, IntPtr module, System.Text.StringBuilder name, int size);

        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool GetModuleInformation(IntPtr process, IntPtr module, out MODULEINFO info, int size);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, System.Text.StringBuilder name, ref int size);

        [StructLayout(LayoutKind.Sequential)]
        private struct MODULEINFO
        {
            public IntPtr BaseOfDll;
            public uint SizeOfImage;
            public IntPtr EntryPoint;
        }

        private static int Main(string[] args)
        {
            Console.WriteLine("probe pid=" + System.Diagnostics.Process.GetCurrentProcess().Id +
                              " toolhelp-visible=" + System.Diagnostics.Process.GetProcesses().Length);

            int pid = 0;
            if (args.Length > 0)
            {
                int.TryParse(args[0], out pid);
            }
            if (pid != 0)
            {
                Console.WriteLine("CAP_DIRECT_PID " + pid + " -> " + Describe(pid));
            }

            int scanned = ScanForGame();
            Console.WriteLine("CAP_SCAN " + (scanned != 0 ? "FOUND pid=" + scanned : "NOT_FOUND"));
            if (pid == 0)
            {
                pid = scanned;
            }
            if (pid == 0)
            {
                pid = FindViaWmi();
            }
            if (pid == 0)
            {
                Console.WriteLine("CAP_WMI_NOT_FOUND");
                return 3;
            }
            Console.WriteLine("CAP_TARGET_PID " + pid);

            IntPtr limited = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_INFORMATION, false, pid);
            Console.WriteLine("CAP_OPEN_QUERY " + (limited != IntPtr.Zero ? "OK" : "FAIL err=" + Marshal.GetLastWin32Error()));
            if (limited != IntPtr.Zero)
            {
                NativeMethods.CloseHandle(limited);
            }

            IntPtr full = NativeMethods.OpenProcess(NativeMethods.PROCESS_ACCESS, false, pid);
            Console.WriteLine("CAP_OPEN_FULL " + (full != IntPtr.Zero ? "OK" : "FAIL err=" + Marshal.GetLastWin32Error()));
            if (full == IntPtr.Zero)
            {
                return 2;
            }

            try
            {
                IntPtr[] modules = new IntPtr[1024];
                int needed;
                if (EnumProcessModulesEx(full, modules, modules.Length * IntPtr.Size, out needed, 0x03))
                {
                    int count = needed / IntPtr.Size;
                    IntPtr main = modules[0];
                    MODULEINFO info;
                    GetModuleInformation(full, main, out info, Marshal.SizeOf(typeof(MODULEINFO)));
                    System.Text.StringBuilder sb = new System.Text.StringBuilder(1024);
                    GetModuleFileNameExW(full, main, sb, sb.Capacity);
                    Console.WriteLine("CAP_MODULES count=" + count + " base=0x" + info.BaseOfDll.ToInt64().ToString("X") + " size=0x" + info.SizeOfImage.ToString("X"));
                    Console.WriteLine("CAP_MAIN " + sb);

                    RemoteMemory memory = new RemoteMemory(full, false);
                    byte[] header = memory.Read((ulong)info.BaseOfDll.ToInt64(), 64);
                    Console.WriteLine("CAP_READ " + (header[0] == 'M' && header[1] == 'Z' ? "OK" : "BAD") + " first=" + BitConverter.ToUInt16(header, 0).ToString("X"));

                    IntPtr alloc = NativeMethods.VirtualAllocEx(full, IntPtr.Zero, new UIntPtr(4096), NativeMethods.MEM_COMMIT | NativeMethods.MEM_RESERVE, NativeMethods.PAGE_READWRITE);
                    Console.WriteLine("CAP_ALLOC " + (alloc != IntPtr.Zero ? "OK 0x" + alloc.ToInt64().ToString("X") : "FAIL err=" + Marshal.GetLastWin32Error()));
                    if (alloc != IntPtr.Zero)
                    {
                        ulong address = (ulong)alloc.ToInt64();
                        memory.Write(address, new byte[] { 0x50, 0x4B, 0x53, 0x50, 1, 2, 3, 4 });
                        byte[] back = memory.Read(address, 8);
                        Console.WriteLine("CAP_WRITE_READBACK " + (back[0] == 0x50 && back[7] == 4 ? "OK" : "BAD"));
                        uint oldProtect;
                        bool protectedOk = NativeMethods.VirtualProtectEx(full, alloc, new UIntPtr(4096), NativeMethods.PAGE_EXECUTE_READ, out oldProtect);
                        Console.WriteLine("CAP_PROTECT " + (protectedOk ? "OK" : "FAIL err=" + Marshal.GetLastWin32Error()));
                        NativeMethods.VirtualFreeEx(full, alloc, UIntPtr.Zero, NativeMethods.MEM_RELEASE);
                        Console.WriteLine("CAP_FREE OK");
                    }

                    // Import table walk on the live process, read-only.
                    try
                    {
                        ImportTarget import = PeImportResolver.FindQpcImport(memory, (ulong)info.BaseOfDll.ToInt64());
                        Console.WriteLine("CAP_QPC_IMPORT slot=0x" + import.IatSlot.ToString("X") + " value=0x" + import.CurrentValue.ToString("X") + " dll=" + import.ImportedDll);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("CAP_QPC_IMPORT FAIL " + ex.Message);
                    }
                }
                else
                {
                    Console.WriteLine("CAP_MODULES FAIL err=" + Marshal.GetLastWin32Error());
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("CAP_ERROR " + ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                NativeMethods.CloseHandle(full);
            }

            var game = System.Diagnostics.Process.GetProcessById(pid);
            game.Refresh();
            Console.WriteLine("CAP_GAME alive=" + !game.HasExited + " responding=" + game.Responding);
            return 0;
        }

        private static int FindViaWmi()
        {
            try
            {
                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                    "SELECT ProcessId FROM Win32_Process WHERE Name='" + TimingBoost.GameExeName + "'"))
                {
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        return Convert.ToInt32(obj["ProcessId"]);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("CAP_WMI_ERROR " + ex.Message);
            }
            return 0;
        }

        private static string Describe(int pid)
        {
            IntPtr h = NativeMethods.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero)
            {
                return "OPEN_FAIL err=" + Marshal.GetLastWin32Error();
            }
            try
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder(1024);
                int size = sb.Capacity;
                if (QueryFullProcessImageNameW(h, 0, sb, ref size))
                {
                    return "OPEN_OK " + sb;
                }
                return "OPEN_OK name_err=" + Marshal.GetLastWin32Error();
            }
            finally
            {
                NativeMethods.CloseHandle(h);
            }
        }

        private static int ScanForGame()
        {
            int opened = 0;
            for (int pid = 4; pid < 65536; pid += 4)
            {
                IntPtr h = NativeMethods.OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (h == IntPtr.Zero)
                {
                    continue;
                }
                opened++;
                try
                {
                    System.Text.StringBuilder sb = new System.Text.StringBuilder(1024);
                    int size = sb.Capacity;
                    if (QueryFullProcessImageNameW(h, 0, sb, ref size) &&
                        sb.ToString().EndsWith(TimingBoost.GameExeName, StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine("CAP_SCAN_HIT " + pid + " " + sb);
                        return pid;
                    }
                }
                finally
                {
                    NativeMethods.CloseHandle(h);
                }
            }
            Console.WriteLine("CAP_SCAN opened " + opened + " processes by pid");
            return 0;
        }
    }
}
