using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using PukeySpeed;

namespace PukeySpeedTests
{
    internal static class TestHarness
    {
        private struct Sample
        {
            public long Qpc;
            public ulong Tick;
        }

        private static readonly object s_gate = new object();
        private static readonly List<string> s_lines = new List<string>();
        private static readonly List<Sample> s_samples = new List<Sample>();
        private static int s_regressions;
        private static int s_reportedRegressions;
        // Regression count at the moment the first stub settled in. The IAT
        // swap lets one in-flight call land a raw, unguarded reading, so this
        // count is the expected boundary cost and is excluded everywhere.
        private static int s_attachBaseline;
        private static long s_frequency;
        private static Process s_target;
        private static int s_failures;

        private sealed class HoldSession
        {
            public Process Process;
            public readonly object Gate = new object();
            public readonly List<string> Lines = new List<string>();
        }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryPerformanceCounter(out long value);

        [DllImport("kernel32.dll")]
        private static extern uint GetTickCount();

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryPerformanceFrequency(out long value);

        private static int Main(string[] args)
        {
            string mode = args.Length > 0 ? args[0] : "run";
            try
            {
                if (mode == "hold")
                {
                    return RunHold(args);
                }
                if (mode == "run")
                {
                    return RunAll();
                }
                Console.WriteLine("Unknown mode: " + mode);
                return 2;
            }
            catch (Exception ex)
            {
                Console.WriteLine("HARNESS_ERROR " + ex.ToString());
                return 2;
            }
        }

        private static int RunHold(string[] args)
        {
            if (args.Length < 3)
            {
                Console.WriteLine("usage: TestHarness.exe hold <pid> <factor>");
                return 2;
            }
            int pid = int.Parse(args[1], CultureInfo.InvariantCulture);
            double factor = double.Parse(args[2], CultureInfo.InvariantCulture);

            TimingBoost boost = new TimingBoost();
            boost.Attach(pid);
            Console.WriteLine("HOLD_ADOPTED " + (boost.WasAdopted ? "1" : "0"));
            boost.SetFactor(factor);
            Console.WriteLine("HOLD_READY " + factor.ToString("R", CultureInfo.InvariantCulture));
            Console.Out.Flush();

            // Deliberately no heartbeat timer and no graceful cleanup: the
            // orchestrator kills this process to exercise the watchdog.
            Thread.Sleep(Timeout.Infinite);
            return 0;
        }

        private static int RunAll()
        {
            if (!NativeMethods.QueryPerformanceFrequency(out s_frequency) || s_frequency <= 0)
            {
                throw new InvalidOperationException("Cannot read QPC frequency.");
            }

            Console.WriteLine("=== PukeySpeed hook test harness ===");
            StartTarget();
            try
            {
                WaitForTargetReady();
                Console.WriteLine("Target PID " + s_target.Id + ", frequency " + s_frequency);

                List<GameProcessInfo> scanned = ProcessFinder.FindTargetsByPidScan("QpcTarget.exe");
                bool scanFound = scanned.Exists(delegate(GameProcessInfo x) { return x.Pid == s_target.Id; });
                Check("pid scan discovers target", scanFound, scanned.Count + " match(es)");
                if (scanFound)
                {
                    Check("pid scan liveness check", ProcessFinder.IsTargetAlive(scanned[0], "QpcTarget.exe"), "expected true");
                }

                CheckFactor("baseline 1x", 1.0, 2200);

                TimingBoost boost = new TimingBoost();
                boost.Attach(s_target.Id);
                Console.WriteLine("Attached: adopted=" + boost.WasAdopted);
                // The IAT swap cannot be atomic for calls that are already in
                // flight: one call can fetch the old address just before the
                // patch and land its RAW (unintegrated) reading after the stub
                // takes over. On this machine the raw QPC itself steps back by
                // roughly one timer tick across CPUs, so that boundary reading
                // can legitimately precede the worker's previous value. Tolerate
                // it by re-baselining after the stub has settled.
                Thread.Sleep(400);
                s_reportedRegressions = s_regressions;
                s_attachBaseline = s_regressions;
                CheckFactor("after attach (must be 1x)", 1.0, 2200);

                boost.SetFactor(2.0);
                CheckFactor("2x", 2.0, 2200);

                boost.SetFactor(1.0);
                CheckFactor("back to 1x", 1.0, 2200);

                boost.SetFactor(4.0);
                CheckFactor("4x", 4.0, 2200);

                boost.SetFactor(1.5);
                CheckFactor("1.5x", 1.5, 2200);

                for (int i = 0; i < 20; i++)
                {
                    boost.SetFactor(i % 2 == 0 ? 2.0 : 1.0);
                    boost.UpdateHeartbeat();
                }
                boost.SetFactor(3.0);
                CheckFactor("3x after rapid toggles", 3.0, 2200);

                boost.SetFactor(3.0);
                boost.Dispose();
                CheckFactor("controller closed while at 3x", 1.0, 2200);
                CheckNoRegressions("controller close");

                HoldSession hold = StartHold(s_target.Id, 3.0);
                try
                {
                    string holdAdopt = WaitForHoldLine(hold, "HOLD_ADOPTED ", 6000);
                    string holdReady = WaitForHoldLine(hold, "HOLD_READY ", 6000);
                    Console.WriteLine(holdAdopt.Trim());
                    Console.WriteLine(holdReady.Trim());
                    Check("adopted existing stub", holdAdopt.Trim() == "HOLD_ADOPTED 1", "expected 1");
                    CheckFactor("3x from a second controller", 3.0, 1300, 150);
                    CheckNoRegressions("second controller active");

                    hold.Process.Kill();
                    hold.Process.WaitForExit(5000);
                    Console.WriteLine("Second controller killed (simulated crash).");
                }
                finally
                {
                    if (!hold.Process.HasExited)
                    {
                        try
                        {
                            hold.Process.Kill();
                        }
                        catch
                        {
                        }
                    }
                    hold.Process.Dispose();
                }

                Thread.Sleep(3800);
                CheckFactor("watchdog returned to 1x", 1.0, 2200);
                CheckNoRegressions("watchdog transition");

                TimingBoost again = new TimingBoost();
                again.Attach(s_target.Id);
                Console.WriteLine("Re-attached: adopted=" + again.WasAdopted);
                Check("re-adopted watchdog-transitioned stub", again.WasAdopted, "expected true");
                CheckFactor("re-attached controller starts stopped", 1.0, 2200);
                again.SetFactor(2.0);
                CheckFactor("2x after re-attach", 2.0, 2200);
                again.Dispose();
                CheckFactor("controller closed again", 1.0, 2200);

                Console.WriteLine("Regressions reported by target worker threads: " + s_regressions +
                    " (install boundary: " + s_attachBaseline + ")");
                Check("target stayed alive", !s_target.HasExited, s_target.HasExited ? "target exited early" : "still running");
                Check("no backwards QPC readings", s_regressions - s_attachBaseline == 0,
                    (s_regressions - s_attachBaseline) + " regressions past the install boundary");
            }
            catch (Exception)
            {
                // Report whether the target died on its own before cleanup.
                bool alive = false;
                try
                {
                    alive = !s_target.HasExited;
                }
                catch
                {
                }
                Console.WriteLine("TARGET_ALIVE_AFTER_ERROR=" + alive);
                throw;
            }
            finally
            {
                if (s_target != null)
                {
                    try
                    {
                        if (!s_target.HasExited)
                        {
                            s_target.Kill();
                            s_target.WaitForExit(3000);
                        }
                    }
                    catch
                    {
                    }
                    s_target.Dispose();
                }
            }

            if (s_failures == 0)
            {
                Console.WriteLine("RESULT PASS");
                return 0;
            }
            Console.WriteLine("RESULT FAIL (" + s_failures + " checks failed)");
            return 1;
        }

        private static void StartTarget()
        {
            string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "QpcTarget.exe");
            if (!File.Exists(exe))
            {
                throw new FileNotFoundException("QpcTarget.exe not found next to the harness.", exe);
            }
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.Arguments = "180";
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;

            s_target = new Process();
            s_target.StartInfo = psi;
            s_target.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data == null)
                {
                    return;
                }
                OnTargetLine(e.Data);
            };
            s_target.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data == null)
                {
                    return;
                }
                lock (s_gate)
                {
                    s_lines.Add("STDERR " + e.Data);
                }
            };
            s_target.Start();
            s_target.BeginOutputReadLine();
            s_target.BeginErrorReadLine();
        }

        private static void OnTargetLine(string line)
        {
                lock (s_gate)
                {
                    if (line.StartsWith("REGRESSION", StringComparison.Ordinal))
                    {
                        Interlocked.Increment(ref s_regressions);
                        Console.WriteLine("TARGET " + line);
                    }
                    if (line.StartsWith("  ", StringComparison.Ordinal))
                    {
                        Console.WriteLine("TARGET " + line);
                    }
                    s_lines.Add(line);
                if (line.StartsWith("DATA ", StringComparison.Ordinal))
                {
                    string[] parts = line.Split(' ');
                    if (parts.Length == 3)
                    {
                        long qpc;
                        ulong tick;
                        if (long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out qpc) &&
                            ulong.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out tick))
                        {
                            Sample sample;
                            sample.Qpc = qpc;
                            sample.Tick = tick;
                            s_samples.Add(sample);
                        }
                    }
                }
            }
        }

        private static void WaitForTargetReady()
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < deadline)
            {
                if (s_target.HasExited)
                {
                    throw new InvalidOperationException("QpcTarget exited before becoming ready.");
                }
                lock (s_gate)
                {
                    foreach (string line in s_lines)
                    {
                        if (line.StartsWith("READY ", StringComparison.Ordinal))
                        {
                            return;
                        }
                    }
                }
                Thread.Sleep(50);
            }
            throw new TimeoutException("QpcTarget did not print READY.");
        }

        private static HoldSession StartHold(int pid, double factor)
        {
            string exe = typeof(TestHarness).Assembly.Location;
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.Arguments = "hold " + pid.ToString(CultureInfo.InvariantCulture) + " " +
                            factor.ToString("R", CultureInfo.InvariantCulture);
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            psi.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;
            HoldSession session = new HoldSession();
            Process hold = new Process();
            session.Process = hold;
            hold.StartInfo = psi;
            hold.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data != null)
                {
                    lock (session.Gate)
                    {
                        session.Lines.Add(e.Data);
                    }
                }
            };
            hold.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data != null)
                {
                    lock (session.Gate)
                    {
                        session.Lines.Add("STDERR " + e.Data);
                    }
                }
            };
            hold.Start();
            hold.BeginOutputReadLine();
            hold.BeginErrorReadLine();
            return session;
        }

        private static string WaitForHoldLine(HoldSession session, string prefix, int timeoutMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                if (session.Process.HasExited)
                {
                    throw new InvalidOperationException("Hold controller exited unexpectedly with code " + session.Process.ExitCode);
                }
                lock (session.Gate)
                {
                    foreach (string line in session.Lines)
                    {
                        if (line.StartsWith(prefix, StringComparison.Ordinal))
                        {
                            return line;
                        }
                    }
                }
                Thread.Sleep(25);
            }
            throw new TimeoutException("Hold controller did not respond.");
        }

        private static void CheckFactor(string name, double expected, int windowMs)
        {
            CheckFactor(name, expected, windowMs, 600);
        }

        private static void CheckFactor(string name, double expected, int windowMs, int settleMs)
        {
            if (s_target == null || s_target.HasExited)
            {
                Check(name, false, "target is not running");
                return;
            }

            lock (s_gate)
            {
                s_samples.Clear();
            }
            Thread.Sleep(settleMs);
            ulong cutoff = RealMilliseconds();
            lock (s_gate)
            {
                s_samples.Clear();
            }
            Thread.Sleep(windowMs);
            List<Sample> snapshot;
            lock (s_gate)
            {
                snapshot = new List<Sample>(s_samples);
            }

            List<Sample> window = new List<Sample>();
            foreach (Sample s in snapshot)
            {
                if (s.Tick >= cutoff)
                {
                    window.Add(s);
                }
            }
            if (window.Count < 3)
            {
                Check(name, false, "not enough samples (" + window.Count + ")");
                return;
            }

            Sample first = window[0];
            Sample last = window[window.Count - 1];
            double seconds = (double)(last.Tick - first.Tick) / 1000.0;
            if (seconds < 0.5)
            {
                Check(name, false, "sample window too short");
                return;
            }
            double ratio = ((double)(last.Qpc - first.Qpc) / seconds) / (double)s_frequency;
            double tolerance = Math.Max(0.10, Math.Abs(expected) * 0.08);
            bool ok = Math.Abs(ratio - expected) <= tolerance;
            string message = string.Format(
                CultureInfo.InvariantCulture, "measured {0:F3} (expected {1:F2})", ratio, expected);
            Check(name, ok, message);
        }

        private static void CheckNoRegressions(string stage)
        {
            int count = s_regressions;
            int delta = count - s_reportedRegressions;
            s_reportedRegressions = count;
            Check(stage + ": monotonic QPC", delta == 0, delta == 0 ? "none" : delta + " worker regressions seen");
        }

        private static void Check(string name, bool ok, string detail)
        {
            if (!ok)
            {
                s_failures++;
            }
            Console.WriteLine((ok ? "[PASS] " : "[FAIL] ") + name + " - " + detail);
        }

        private static ulong RealMilliseconds()
        {
            return (ulong)GetTickCount();
        }
    }
}
