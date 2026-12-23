using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PukeySpeed
{
    internal sealed class GameProcessInfo
    {
        public int Pid;
        public string ExeName;
        public string ImagePath;
        public bool HasWindow;
        public DateTime StartTime;
    }

    internal static class ProcessFinder
    {
        /// <summary>Number of processes seen in the most recent Toolhelp snapshot.</summary>
        public static int LastScannedCount { get; private set; }

        /// <summary>
        /// Fast path: Toolhelp snapshot. Some anti-cheat drivers filter this
        /// enumeration for unsigned programs; the caller falls back to
        /// <see cref="FindTargetsByPidScan"/> when this yields nothing.
        /// </summary>
        public static List<GameProcessInfo> FindTargets(string exeName)
        {
            List<GameProcessInfo> found = new List<GameProcessInfo>();
            LastScannedCount = 0;
            IntPtr snapshot = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.TH32CS_SNAPPROCESS, 0);
            if (snapshot == new IntPtr(-1) || snapshot == IntPtr.Zero)
            {
                return found;
            }

            try
            {
                NativeMethods.PROCESSENTRY32W entry = new NativeMethods.PROCESSENTRY32W();
                entry.dwSize = (uint)Marshal.SizeOf(typeof(NativeMethods.PROCESSENTRY32W));
                if (!NativeMethods.Process32FirstW(snapshot, ref entry))
                {
                    return found;
                }

                do
                {
                    LastScannedCount++;
                    if (!string.Equals(entry.szExeFile, exeName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    GameProcessInfo info = new GameProcessInfo();
                    info.Pid = (int)entry.th32ProcessID;
                    info.ExeName = entry.szExeFile;
                    info.ImagePath = null;
                    info.HasWindow = false;
                    info.StartTime = DateTime.MinValue;
                    try
                    {
                        using (System.Diagnostics.Process p = System.Diagnostics.Process.GetProcessById(info.Pid))
                        {
                            info.HasWindow = p.MainWindowHandle != IntPtr.Zero;
                            try
                            {
                                info.StartTime = p.StartTime;
                            }
                            catch
                            {
                            }
                        }
                    }
                    catch
                    {
                    }
                    found.Add(info);
                }
                while (NativeMethods.Process32NextW(snapshot, ref entry));
            }
            finally
            {
                NativeMethods.CloseHandle(snapshot);
            }

            Sort(found);
            return found;
        }

        /// <summary>
        /// Fallback: probe every possible PID with OpenProcess and ask for the
        /// image path. Process enumeration can be filtered, but opening a PID
        /// by number still works on such systems. Takes a few hundred
        /// milliseconds; run it off the UI thread.
        /// </summary>
        public static List<GameProcessInfo> FindTargetsByPidScan(string exeName)
        {
            List<GameProcessInfo> found = new List<GameProcessInfo>();
            StringBuilder path = new StringBuilder(1024);
            for (int pid = 4; pid < 65536; pid += 4)
            {
                IntPtr handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (handle == IntPtr.Zero)
                {
                    continue;
                }
                try
                {
                    GameProcessInfo info = Describe(handle, pid, exeName, path);
                    if (info != null)
                    {
                        found.Add(info);
                    }
                }
                finally
                {
                    NativeMethods.CloseHandle(handle);
                }
            }
            Sort(found);
            return found;
        }

        /// <summary>Cheap liveness check for a target found by the PID scan.</summary>
        public static bool IsTargetAlive(GameProcessInfo target, string exeName)
        {
            if (target == null || target.Pid <= 0)
            {
                return false;
            }
            IntPtr handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, target.Pid);
            if (handle == IntPtr.Zero)
            {
                return false;
            }
            try
            {
                // A process that has exited but still owns an open handle
                // somewhere keeps its PID; OpenProcess then succeeds and the
                // image name is still readable. Treat it as gone.
                if (!IsProcessAlive(handle))
                {
                    return false;
                }
                return Describe(handle, target.Pid, exeName, new StringBuilder(1024)) != null;
            }
            finally
            {
                NativeMethods.CloseHandle(handle);
            }
        }

        /// <summary>Handle-based liveness; independent of process enumeration.</summary>
        public static bool IsProcessAlive(IntPtr processHandle)
        {
            if (processHandle == IntPtr.Zero)
            {
                return false;
            }

            uint exitCode;
            if (!NativeMethods.GetExitCodeProcess(processHandle, out exitCode))
            {
                return false;
            }
            return exitCode == NativeMethods.STILL_ACTIVE;
        }

        private static GameProcessInfo Describe(IntPtr handle, int pid, string exeName, StringBuilder path)
        {
            path.Length = 0;
            int size = path.Capacity;
            if (!NativeMethods.QueryFullProcessImageNameW(handle, 0, path, ref size))
            {
                return null;
            }
            string fullPath = path.ToString();
            string name;
            try
            {
                name = Path.GetFileName(fullPath);
            }
            catch
            {
                return null;
            }
            if (!string.Equals(name, exeName, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            GameProcessInfo info = new GameProcessInfo();
            info.Pid = pid;
            info.ExeName = name;
            info.ImagePath = fullPath;
            info.HasWindow = false;
            info.StartTime = DateTime.MinValue;
            long creation, exit, kernel, user;
            if (NativeMethods.GetProcessTimes(handle, out creation, out exit, out kernel, out user) && creation > 0)
            {
                try
                {
                    info.StartTime = DateTime.FromFileTime(creation);
                }
                catch
                {
                }
            }
            return info;
        }

        private static void Sort(List<GameProcessInfo> found)
        {
            found.Sort(delegate(GameProcessInfo a, GameProcessInfo b)
            {
                if (a.HasWindow != b.HasWindow)
                {
                    return a.HasWindow ? -1 : 1;
                }
                int byTime = b.StartTime.CompareTo(a.StartTime);
                if (byTime != 0)
                {
                    return byTime;
                }
                return a.Pid.CompareTo(b.Pid);
            });
        }
    }
}
