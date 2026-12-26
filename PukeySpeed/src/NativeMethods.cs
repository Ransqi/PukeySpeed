using System;
using System.Runtime.InteropServices;
using System.Text;

namespace PukeySpeed
{
    internal static class NativeMethods
    {
        internal const uint PROCESS_VM_OPERATION = 0x0008;
        internal const uint PROCESS_VM_READ = 0x0010;
        internal const uint PROCESS_VM_WRITE = 0x0020;
        internal const uint PROCESS_QUERY_INFORMATION = 0x0400;
        internal const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        internal const uint SYNCHRONIZE = 0x00100000;
        internal const uint PROCESS_ACCESS =
            PROCESS_VM_OPERATION | PROCESS_VM_READ | PROCESS_VM_WRITE |
            PROCESS_QUERY_INFORMATION | SYNCHRONIZE;

        internal const uint MEM_COMMIT = 0x1000;
        internal const uint MEM_RESERVE = 0x2000;
        internal const uint MEM_RELEASE = 0x8000;

        internal const uint PAGE_READWRITE = 0x04;
        internal const uint PAGE_EXECUTE_READ = 0x20;

        internal const uint TH32CS_SNAPPROCESS = 0x00000002;
        internal const uint STILL_ACTIVE = 259;
        internal const uint LIST_MODULES_ALL = 0x03;

        [StructLayout(LayoutKind.Sequential)]
        internal struct MODULEINFO
        {
            public IntPtr BaseOfDll;
            public uint SizeOfImage;
            public IntPtr EntryPoint;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct PROCESSENTRY32W
        {
            public uint dwSize;
            public uint cntUsage;
            public uint th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID;
            public uint cntThreads;
            public uint th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ReadProcessMemory(
            IntPtr hProcess,
            IntPtr lpBaseAddress,
            [Out] byte[] lpBuffer,
            UIntPtr nSize,
            out UIntPtr lpNumberOfBytesRead);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool WriteProcessMemory(
            IntPtr hProcess,
            IntPtr lpBaseAddress,
            byte[] lpBuffer,
            UIntPtr nSize,
            out UIntPtr lpNumberOfBytesWritten);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr VirtualAllocEx(
            IntPtr hProcess,
            IntPtr lpAddress,
            UIntPtr dwSize,
            uint flAllocationType,
            uint flProtect);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool VirtualFreeEx(
            IntPtr hProcess,
            IntPtr lpAddress,
            UIntPtr dwSize,
            uint dwFreeType);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool VirtualProtectEx(
            IntPtr hProcess,
            IntPtr lpAddress,
            UIntPtr dwSize,
            uint flNewProtect,
            out uint lpflOldProtect);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWow64Process(IntPtr hProcess, out bool wow64Process);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        internal static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool QueryPerformanceCounter(out long lpPerformanceCount);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool QueryPerformanceFrequency(out long lpFrequency);

        // PF_COMPARE64EXCHANGE128. The v3 stub advances its virtual clock with
        // lock cmpxchg16b, which needs this CPU feature; every x64 CPU that can
        // run the game has it, but the check keeps the failure mode explicit.
        internal const uint PF_COMPARE64EXCHANGE128 = 14;

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsProcessorFeaturePresent(uint processorFeature);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("dwmapi.dll")]
        internal static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

        [DllImport("user32.dll")]
        internal static extern uint GetDpiForSystem();

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool QueryFullProcessImageNameW(
            IntPtr hProcess,
            uint dwFlags,
            StringBuilder lpExeName,
            ref int lpdwSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetProcessTimes(
            IntPtr hProcess,
            out long lpCreationTime,
            out long lpExitTime,
            out long lpKernelTime,
            out long lpUserTime);

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumProcessModulesEx(
            IntPtr hProcess,
            [Out] IntPtr[] lphModule,
            int cb,
            out int lpcbNeeded,
            uint dwFilterFlag);

        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetModuleInformation(
            IntPtr hProcess,
            IntPtr hModule,
            out MODULEINFO lpmodinfo,
            int cb);

        [DllImport("psapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        internal static extern int GetModuleBaseNameW(
            IntPtr hProcess,
            IntPtr hModule,
            StringBuilder lpBaseName,
            int nSize);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool OpenProcessToken(IntPtr hProcess, uint desiredAccess, out IntPtr tokenHandle);

        [DllImport("kernel32.dll")]
        internal static extern IntPtr GetCurrentProcess();

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetTokenInformation(
            IntPtr tokenHandle,
            int tokenInformationClass,
            out int tokenInformation,
            int tokenInformationLength,
            out int returnLength);

        [DllImport("advapi32.dll", SetLastError = true, EntryPoint = "GetTokenInformation")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetTokenInformationBuffer(
            IntPtr tokenHandle,
            int tokenInformationClass,
            [Out] byte[] tokenInformation,
            int tokenInformationLength,
            out int returnLength);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool ConvertSidToStringSidW(IntPtr sid, out IntPtr stringSid);

        [DllImport("kernel32.dll")]
        internal static extern IntPtr LocalFree(IntPtr hMem);

        internal const uint TOKEN_QUERY = 0x0008;
        internal const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
        internal const int TokenElevation = 20;
        internal const int TokenIntegrityLevel = 25;

        [StructLayout(LayoutKind.Sequential)]
        internal struct LUID
        {
            public uint LowPart;
            public int HighPart;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct TOKEN_PRIVILEGES
        {
            public uint PrivilegeCount;
            public LUID Luid;
            public uint Attributes;
        }

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool LookupPrivilegeValueW(string systemName, string name, out LUID luid);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AdjustTokenPrivileges(
            IntPtr tokenHandle,
            bool disableAllPrivileges,
            ref TOKEN_PRIVILEGES newState,
            int bufferLength,
            IntPtr previousState,
            IntPtr returnLength);

        internal const uint SE_PRIVILEGE_ENABLED = 0x00000002;

        /// <summary>
        /// Enables SeDebugPrivilege on the current process token. When held, the
        /// kernel grants PROCESS_ALL_ACCESS to any process regardless of its DACL,
        /// which is what lets an elevated tool attach to a game whose security
        /// descriptor was tightened by its launcher. Returns true when the
        /// privilege was present and enabled.
        /// </summary>
        internal static bool EnableDebugPrivilege()
        {
            IntPtr token;
            if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out token))
            {
                return false;
            }
            try
            {
                LUID luid;
                if (!LookupPrivilegeValueW(null, "SeDebugPrivilege", out luid))
                {
                    return false;
                }
                TOKEN_PRIVILEGES tp = new TOKEN_PRIVILEGES();
                tp.PrivilegeCount = 1;
                tp.Luid = luid;
                tp.Attributes = SE_PRIVILEGE_ENABLED;
                if (!AdjustTokenPrivileges(token, false, ref tp, Marshal.SizeOf(typeof(TOKEN_PRIVILEGES)), IntPtr.Zero, IntPtr.Zero))
                {
                    return false;
                }
                // AdjustTokenPrivileges returns success even when the privilege is
                // not present; ERROR_NOT_ALL_ASSIGNED (1300) tells us that.
                return Marshal.GetLastWin32Error() == 0;
            }
            finally
            {
                CloseHandle(token);
            }
        }

        /// <summary>
        /// Returns the integrity level RID of the current process. These are the
        /// sub-authority values Windows actually uses (not the 0x1000-aligned
        /// constants): 0x0000 Untrusted, 0x1000 Low, 0x2000 Medium,
        /// 0x3000 High, 0x4000 System.
        /// With UAC disabled (EnableLUA=0) TokenElevation is meaningless, so the
        /// integrity RID is the only reliable "can I touch a High process" test.
        /// </summary>
        internal static int GetCurrentIntegrityRid()
        {
            return GetIntegrityRidFromToken(GetCurrentProcess());
        }

        /// <summary>Integrity level RID of another process; 0 when it cannot be opened.</summary>
        internal static int GetProcessIntegrityRid(int pid)
        {
            // QUERY_LIMITED is enough to read the token and is the one access
            // that a lower-integrity process is still granted.
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero)
            {
                return 0;
            }
            try
            {
                return GetIntegrityRidFromToken(h);
            }
            finally
            {
                CloseHandle(h);
            }
        }

        private static int GetIntegrityRidFromToken(IntPtr process)
        {
            IntPtr token;
            if (!OpenProcessToken(process, TOKEN_QUERY, out token))
            {
                return 0;
            }
            try
            {
                // TOKEN_MANDATORY_LABEL { PSID LabelSid; DWORD Attributes; }.
                // The PSID is a pointer stored in the first 8 bytes on x64, so
                // the buffer must be at least pointer-sized and aligned.
                byte[] buf = new byte[64];
                int returned;
                if (!GetTokenInformationBuffer(token, TokenIntegrityLevel, buf, buf.Length, out returned))
                {
                    return 0;
                }
                // Buffer starts with the SID pointer only when the API wrote
                // a TOKEN_MANDATORY_LABEL; verify it looks like a pointer.
                long sidRaw = BitConverter.ToInt64(buf, 0);
                if (sidRaw == 0)
                {
                    return 0;
                }
                IntPtr sid = (IntPtr)sidRaw;
                IntPtr stringSid;
                if (!ConvertSidToStringSidW(sid, out stringSid))
                {
                    return 0;
                }
                try
                {
                    string s = Marshal.PtrToStringUni(stringSid); // S-1-16-xxxx
                    int dash = s.LastIndexOf('-');
                    int rid;
                    return int.TryParse(s.Substring(dash + 1), out rid) ? rid : 0;
                }
                finally
                {
                    LocalFree(stringSid);
                }
            }
            finally
            {
                CloseHandle(token);
            }
        }

        /// <summary>True when this process can open High-integrity processes for write access.</summary>
        internal static bool IsCurrentProcessHighIntegrity()
        {
            return GetCurrentIntegrityRid() >= 0x3000;
        }

        /// <summary>Returns true when the current process is running elevated (as Administrator).</summary>
        internal static bool IsCurrentProcessElevated()
        {
            // GetCurrentProcess() returns a pseudo-handle that needs no
            // PROCESS_ALL_ACCESS open, so this works even under restricted
            // tokens where Process.Handle throws Win32Exception.
            IntPtr process = GetCurrentProcess();
            if (process == IntPtr.Zero)
            {
                return false;
            }
            IntPtr token;
            if (!OpenProcessToken(process, TOKEN_QUERY, out token))
            {
                return false;
            }
            try
            {
                int elevated;
                int returnLength;
                if (!GetTokenInformation(token, TokenElevation, out elevated, sizeof(int), out returnLength))
                {
                    return false;
                }
                return elevated != 0;
            }
            finally
            {
                CloseHandle(token);
            }
        }

        /// <summary>
        /// Checks whether a process can be opened with full memory access. Used to tell
        /// "target runs elevated" apart from "a security tool blocks cross-process writes".
        /// </summary>
        internal static AccessProbeResult ProbeProcessAccess(int pid)
        {
            IntPtr limited = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (limited == IntPtr.Zero)
            {
                return AccessProbeResult.NotFoundOrBlocked;
            }
            CloseHandle(limited);

            IntPtr query = OpenProcess(PROCESS_QUERY_INFORMATION, false, pid);
            if (query == IntPtr.Zero)
            {
                return AccessProbeResult.QueryDenied;
            }
            CloseHandle(query);

            IntPtr read = OpenProcess(PROCESS_VM_READ, false, pid);
            if (read == IntPtr.Zero)
            {
                return AccessProbeResult.ReadDenied;
            }
            CloseHandle(read);

            return AccessProbeResult.FullDenied;
        }
    }

    internal enum AccessProbeResult
    {
        NotFoundOrBlocked,
        QueryDenied,
        ReadDenied,
        FullDenied
    }
}
