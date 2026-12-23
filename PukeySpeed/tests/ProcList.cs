using System;
using System.Runtime.InteropServices;
using PukeySpeed;

namespace PukeySpeedTests
{
    internal static class ProcList
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);

        private static int Main(string[] args)
        {
            string filter = args.Length > 0 ? args[0] : "PUKEY";
            Console.WriteLine("pid=" + System.Diagnostics.Process.GetCurrentProcess().Id +
                              " session=" + System.Diagnostics.Process.GetCurrentProcess().SessionId);
            IntPtr raw = CreateToolhelp32Snapshot(NativeMethods.TH32CS_SNAPPROCESS, 0);
            Console.WriteLine("raw snapshot=0x" + raw.ToInt64().ToString("X") + " err=" + Marshal.GetLastWin32Error());
            if (raw != IntPtr.Zero && raw != new IntPtr(-1))
            {
                NativeMethods.CloseHandle(raw);
            }

            NativeMethods.PROCESSENTRY32W entry = new NativeMethods.PROCESSENTRY32W();
            entry.dwSize = (uint)Marshal.SizeOf(typeof(NativeMethods.PROCESSENTRY32W));
            Console.WriteLine("struct size=" + entry.dwSize);
            int total = 0;
            IntPtr snap = CreateToolhelp32Snapshot(NativeMethods.TH32CS_SNAPPROCESS, 0);
            if (NativeMethods.Process32FirstW(snap, ref entry))
            {
                do
                {
                    total++;
                    Console.WriteLine("  #" + total + " pid=" + entry.th32ProcessID + " size=" + entry.dwSize + " [" + entry.szExeFile + "]");
                    if (entry.szExeFile.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        Console.WriteLine("ENTRY pid=" + entry.th32ProcessID + " name=[" + entry.szExeFile + "] len=" + entry.szExeFile.Length);
                    }
                }
                while (NativeMethods.Process32NextW(snap, ref entry));
                Console.WriteLine("Process32NextW stopped, last error=" + Marshal.GetLastWin32Error());
            }
            NativeMethods.CloseHandle(snap);
            Console.WriteLine("total entries=" + total);

            var all = System.Diagnostics.Process.GetProcesses();
            Console.WriteLine("GetProcesses count=" + all.Length);
            foreach (var p in all)
            {
                if (p.ProcessName.IndexOf("PUKEY", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    p.ProcessName.Equals("steam", StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine("DOTNET pid=" + p.Id + " name=" + p.ProcessName + " session=" + p.SessionId);
                }
            }

            var found = ProcessFinder.FindTargets(TimingBoost.GameExeName);
            Console.WriteLine("FindTargets(" + TimingBoost.GameExeName + ") -> " + found.Count);
            return 0;
        }
    }
}
