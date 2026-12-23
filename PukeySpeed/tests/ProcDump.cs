using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using PukeySpeed;

namespace PukeySpeedTests
{
    /// <summary>Dumps the Toolhelp-visible process list to a file.</summary>
    internal static class ProcDump
    {
        private static int Main(string[] args)
        {
            string path = args.Length > 0 ? args[0] : "proc-dump.txt";
            List<string> lines = new List<string>();
            NativeMethods.PROCESSENTRY32W entry = new NativeMethods.PROCESSENTRY32W();
            entry.dwSize = (uint)Marshal.SizeOf(typeof(NativeMethods.PROCESSENTRY32W));
            IntPtr snap = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.TH32CS_SNAPPROCESS, 0);
            if (NativeMethods.Process32FirstW(snap, ref entry))
            {
                do
                {
                    lines.Add(entry.th32ProcessID + "\t" + entry.th32ParentProcessID + "\t" + entry.szExeFile);
                }
                while (NativeMethods.Process32NextW(snap, ref entry));
            }
            NativeMethods.CloseHandle(snap);
            File.WriteAllLines(path, lines, Encoding.UTF8);
            Console.WriteLine("dumped " + lines.Count + " to " + path);
            return 0;
        }
    }
}
