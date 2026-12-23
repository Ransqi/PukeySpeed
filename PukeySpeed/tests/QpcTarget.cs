using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace PukeySpeedTests
{
    /// <summary>
    /// Tiny test subject that reads its clock through its own import table.
    /// It reports the (possibly hooked) QPC value next to the unhooked
    /// GetTickCount64 value so the harness can measure the effective factor.
    /// </summary>
    internal static class QpcTarget
    {
        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryPerformanceCounter(out long value);

        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        private static volatile bool s_stop;
        private static int s_regressions;

        private static int Main(string[] args)
        {
            int seconds = 120;
            if (args.Length > 0)
            {
                int.TryParse(args[0], out seconds);
            }

            Thread workerA = new Thread(Worker);
            Thread workerB = new Thread(Worker);
            workerA.IsBackground = true;
            workerB.IsBackground = true;
            workerA.Start();
            workerB.Start();

            Console.WriteLine("READY " + System.Diagnostics.Process.GetCurrentProcess().Id);
            Console.Out.Flush();

            DateTime end = DateTime.UtcNow.AddSeconds(seconds);
            while (!s_stop && DateTime.UtcNow < end)
            {
                long qpc;
                QueryPerformanceCounter(out qpc);
                ulong tick = GetTickCount64();
                Console.WriteLine("DATA " + qpc + " " + tick);
                Console.Out.Flush();
                Thread.Sleep(100);
            }

            s_stop = true;
            Console.WriteLine("DONE errors=" + s_regressions);
            Console.Out.Flush();
            return 0;
        }

        private static void Worker()
        {
            long last;
            QueryPerformanceCounter(out last);
            int spin = 0;
            while (!s_stop)
            {
                long now;
                QueryPerformanceCounter(out now);
                if (now < last)
                {
                    int count = Interlocked.Increment(ref s_regressions);
                    if (count <= 10)
                    {
                        Console.WriteLine("REGRESSION " + last + " " + now);
                        Console.Out.Flush();
                    }
                }
                last = now;
                spin++;
                if ((spin & 0xFFF) == 0)
                {
                    Thread.Sleep(0);
                }
            }
        }
    }
}
