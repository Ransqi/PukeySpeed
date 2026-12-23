using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

internal static class LaunchProbe
{
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static int Main(string[] args)
    {
        string exe = args.Length > 0 ? args[0] : @"D:\program\dev\pukey-speed\dist\PukeySpeed.exe";
        if (!File.Exists(exe))
        {
            Console.WriteLine("not found: " + exe);
            return 2;
        }
        ProcessStartInfo psi = new ProcessStartInfo();
        psi.FileName = exe;
        psi.UseShellExecute = false;
        psi.WorkingDirectory = Path.GetDirectoryName(exe);
        Process p = Process.Start(psi);
        try
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < deadline && p.MainWindowHandle == IntPtr.Zero && !p.HasExited)
            {
                System.Threading.Thread.Sleep(50);
                p.Refresh();
            }
            if (p.HasExited)
            {
                Console.WriteLine("app exited early code=" + p.ExitCode);
                return 1;
            }
            Console.WriteLine("app pid=" + p.Id + " hwnd=0x" + p.MainWindowHandle.ToInt64().ToString("X") + " title=[" + p.MainWindowTitle + "]");
            if (p.MainWindowHandle == IntPtr.Zero)
            {
                Console.WriteLine("no main window");
                return 1;
            }
            PostMessage(p.MainWindowHandle, 0x0010, IntPtr.Zero, IntPtr.Zero);
            if (!p.WaitForExit(5000))
            {
                Console.WriteLine("close timed out; killing");
                p.Kill();
                p.WaitForExit(3000);
                return 1;
            }
            Console.WriteLine("closed cleanly code=" + p.ExitCode);
            return 0;
        }
        finally
        {
            if (!p.HasExited)
            {
                p.Kill();
                p.WaitForExit(3000);
            }
            p.Dispose();
        }
    }
}
