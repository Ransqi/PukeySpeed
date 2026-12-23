using System;
using System.Runtime.InteropServices;
using System.Text;

// Standalone probe: tries each OpenProcess access level against a PID and
// prints which succeed and which are refused. Used to diagnose error 5.
static class AccessProbe
{
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int ret);
    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool IsWow64Process(IntPtr h, out bool wow);

    const uint QUERY_LIMITED = 0x1000, QUERY = 0x0400, VM_READ = 0x0010, VM_WRITE = 0x0020, VM_OP = 0x0008, SYNC = 0x00100000;

    static string Try(string label, uint access, int pid)
    {
        IntPtr h = OpenProcess(access, false, pid);
        if (h == IntPtr.Zero)
        {
            return label + ": DENIED err=" + Marshal.GetLastWin32Error();
        }
        CloseHandle(h);
        return label + ": ok";
    }

    static void Main(string[] args)
    {
        int pid = args.Length > 0 ? int.Parse(args[0]) : 0;
        Console.WriteLine("probe pid=" + pid);
        Console.WriteLine("elevated=" + IsElevated());

        if (pid == 0) return;

        Console.WriteLine(Try("QUERY_LIMITED", QUERY_LIMITED, pid));
        Console.WriteLine(Try("QUERY", QUERY, pid));
        Console.WriteLine(Try("VM_READ", VM_READ, pid));
        Console.WriteLine(Try("VM_READ|QUERY", VM_READ | QUERY, pid));
        Console.WriteLine(Try("VM_OP", VM_OP, pid));
        Console.WriteLine(Try("VM_WRITE", VM_WRITE, pid));
        Console.WriteLine(Try("VM_OP|VM_WRITE|VM_READ|QUERY|SYNC", VM_OP | VM_WRITE | VM_READ | QUERY | SYNC, pid));
        Console.WriteLine(Try("ALL(0x1F0FFF)", 0x1F0FFF, pid));

        IntPtr hq = OpenProcess(QUERY_LIMITED, false, pid);
        if (hq != IntPtr.Zero)
        {
            StringBuilder sb = new StringBuilder(1024);
            int size = sb.Capacity;
            Console.WriteLine("image=" + (QueryFullProcessImageNameW(hq, 0, sb, ref size) ? sb.ToString() : "ERR " + Marshal.GetLastWin32Error()));
            uint code;
            Console.WriteLine("exitcode=" + (GetExitCodeProcess(hq, out code) ? code.ToString() : "ERR"));
            bool wow;
            Console.WriteLine("wow64=" + (IsWow64Process(hq, out wow) ? wow.ToString() : "ERR"));
            IntPtr tok;
            if (OpenProcessToken(hq, 0x0008, out tok))
            {
                int elev, rl;
                Console.WriteLine("target elevated=" + (GetTokenInformation(tok, 20, out elev, 4, out rl) ? elev.ToString() : "ERR"));
                CloseHandle(tok);
            }
            else Console.WriteLine("target token: ERR " + Marshal.GetLastWin32Error());
            CloseHandle(hq);
        }
    }

    static bool IsElevated()
    {
        IntPtr tok;
        if (!OpenProcessToken(GetCurrentProcess(), 0x0008, out tok)) return false;
        int elev, rl;
        bool r = GetTokenInformation(tok, 20, out elev, 4, out rl) && elev != 0;
        CloseHandle(tok);
        return r;
    }
}
