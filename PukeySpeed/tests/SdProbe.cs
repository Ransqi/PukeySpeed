using System;
using System.Runtime.InteropServices;
using System.Text;

// Dumps the process security descriptor (SDDL) and integrity SIDs for a PID.
// Pure native APIs only, so it compiles without System.Security.AccessControl.
static class SdProbe
{
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetKernelObjectSecurity(IntPtr h, int info, byte[] sd, int len, out int needed);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetTokenInformation(IntPtr token, int cls, byte[] info, int len, out int ret);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool ConvertSecurityDescriptorToStringSecurityDescriptorW(
        byte[] sd, uint revision, uint info, out IntPtr str, out uint len);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool ConvertSidToStringSidW(IntPtr sid, out IntPtr str);
    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr p);
    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();

    const uint QUERY_LIMITED = 0x1000, READ_CONTROL = 0x20000;
    const int LABEL = 0x10, DACL = 0x4, OWNER = 0x1, GROUP = 0x2;
    const uint ALL_INFO = 0x17; // OWNER|GROUP|DACL|LABEL
    const int TokenIntegrityLevel = 25;

    static void Main(string[] args)
    {
        int pid = args.Length > 0 ? int.Parse(args[0]) : 0;
        Console.WriteLine("sd probe pid=" + pid);

        IntPtr h = OpenProcess(QUERY_LIMITED | READ_CONTROL, false, pid);
        if (h == IntPtr.Zero)
        {
            Console.WriteLine("OpenProcess(QUERY_LIMITED|READ_CONTROL) err=" + Marshal.GetLastWin32Error());
            // retry with QUERY_LIMITED only; READ_CONTROL may itself be denied
            h = OpenProcess(QUERY_LIMITED, false, pid);
            if (h == IntPtr.Zero) { Console.WriteLine("OpenProcess(QUERY_LIMITED) err=" + Marshal.GetLastWin32Error()); return; }
            Console.WriteLine("(READ_CONTROL denied; SDDL unavailable, dumping token only)");
        }
        try
        {
            DumpSddl(h);
            DumpIntegrity(h, "target");
        }
        finally { CloseHandle(h); }
        DumpIntegrity(GetCurrentProcess(), "self");
    }

    static void DumpSddl(IntPtr h)
    {
        int needed;
        GetKernelObjectSecurity(h, (int)ALL_INFO, null, 0, out needed);
        if (needed <= 0) { Console.WriteLine("GetKernelObjectSecurity size err=" + Marshal.GetLastWin32Error()); return; }
        byte[] sd = new byte[needed];
        if (!GetKernelObjectSecurity(h, (int)ALL_INFO, sd, sd.Length, out needed))
        {
            Console.WriteLine("GetKernelObjectSecurity err=" + Marshal.GetLastWin32Error());
            return;
        }
        IntPtr str; uint len;
        if (ConvertSecurityDescriptorToStringSecurityDescriptorW(sd, 1, ALL_INFO, out str, out len))
        {
            Console.WriteLine("SDDL=" + Marshal.PtrToStringUni(str));
            LocalFree(str);
        }
        else Console.WriteLine("ConvertSDToString err=" + Marshal.GetLastWin32Error());
    }

    static void DumpIntegrity(IntPtr process, string label)
    {
        IntPtr tok;
        if (!OpenProcessToken(process, 0x0008, out tok))
        {
            Console.WriteLine(label + " OpenProcessToken err=" + Marshal.GetLastWin32Error());
            return;
        }
        try
        {
            byte[] buf = new byte[64];
            int ret;
            if (!GetTokenInformation(tok, TokenIntegrityLevel, buf, buf.Length, out ret))
            {
                Console.WriteLine(label + " GetTokenInformation(Integrity) err=" + Marshal.GetLastWin32Error());
                return;
            }
            IntPtr sid = (IntPtr)BitConverter.ToInt64(buf, 0);
            IntPtr str;
            if (ConvertSidToStringSidW(sid, out str))
            {
                Console.WriteLine(label + " integrity SID=" + Marshal.PtrToStringUni(str));
                LocalFree(str);
            }
            // TokenElevation (20) too
            int elev, r2;
            if (GetTokenInformation(tok, 20, buf, 4, out r2))
                Console.WriteLine(label + " elevated=" + BitConverter.ToInt32(buf, 0));
        }
        finally { CloseHandle(tok); }
    }
}
