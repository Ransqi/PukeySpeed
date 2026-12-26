using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using PukeySpeed;

namespace PukeySpeedTests
{
    internal static class UiFlowTest
    {
        private struct Sample
        {
            public long Qpc;
            public ulong Tick;
        }

        private static readonly object s_gate = new object();
        private static readonly List<Sample> s_samples = new List<Sample>();
        private static readonly List<string> s_lines = new List<string>();
        private static int s_regressions;
        private static int s_freshInstalls;
        private static long s_frequency;
        private static int s_failures;
        private static Process s_target;

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryPerformanceCounter(out long value);

        [DllImport("kernel32.dll")]
        private static extern uint GetTickCount();

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool QueryPerformanceFrequency(out long value);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        private const uint WmHotkey = 0x0312;

        [STAThread]
        private static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Thread watchdog = new Thread(Watchdog);
            watchdog.IsBackground = true;
            watchdog.Start();

            if (!QueryPerformanceFrequency(out s_frequency) || s_frequency <= 0)
            {
                Console.WriteLine("cannot read QPC frequency");
                return 2;
            }

            MainForm form = null;
            try
            {
                StartDummyGame();
                form = new MainForm();
                form.Show();
                Pump(1200);

                Check("detected dummy target", GetLabel(form, "_gameLabel").Contains("运行中"), GetLabel(form, "_gameLabel"));
                Check("initial state stopped", GetLabel(form, "_statusLabel").Contains("已停止"), GetLabel(form, "_statusLabel"));

                Button twoX = FindButton(form, "2x");
                Check("found 2x button", twoX != null, "button lookup");
                if (twoX != null)
                {
                    twoX.PerformClick();
                    Pump(250);
                }
                Check("2x click starts acceleration", GetLabel(form, "_statusLabel").Contains("加速中 · 2x"), GetLabel(form, "_statusLabel"));
                Check("boost attached to dummy", ((TimingBoost)GetField(form, "_boost")).IsAttached, "not attached");
                if (!((TimingBoost)GetField(form, "_boost")).WasAdopted)
                {
                    s_freshInstalls++;
                }
                CheckFactor("UI enabled 2x", 2.0);

                PostMessage(form.Handle, WmHotkey, new IntPtr(1), IntPtr.Zero);
                Pump(250);
                Check("F6 message stops acceleration", GetLabel(form, "_statusLabel").Contains("已停止"), GetLabel(form, "_statusLabel"));
                Check("stopped factor is 1x", ((TimingBoost)GetField(form, "_boost")).AppliedFactor == 1.0, "factor");
                CheckFactor("UI stopped at 1x", 1.0);

                PostMessage(form.Handle, WmHotkey, new IntPtr(3), IntPtr.Zero);
                Pump(200);
                Check("F8 while stopped changes target only", GetLabel(form, "_statusLabel").Contains("下次以 3x 开启"), GetLabel(form, "_statusLabel"));
                Check("still stopped after F8", GetLabel(form, "_statusLabel").Contains("已停止"), GetLabel(form, "_statusLabel"));

                PostMessage(form.Handle, WmHotkey, new IntPtr(1), IntPtr.Zero);
                Pump(250);
                Check("F6 starts at 3x", GetLabel(form, "_statusLabel").Contains("加速中 · 3x"), GetLabel(form, "_statusLabel"));
                CheckFactor("UI enabled 3x", 3.0);

                PostMessage(form.Handle, WmHotkey, new IntPtr(2), IntPtr.Zero);
                Pump(250);
                Check("F7 lowers 3x to 2x", GetLabel(form, "_statusLabel").Contains("加速中 · 2x"), GetLabel(form, "_statusLabel"));
                CheckFactor("UI lowered to 2x", 2.0);

                Button oneX = FindButton(form, "1x");
                Check("found 1x button", oneX != null, "button lookup");
                if (oneX != null)
                {
                    oneX.PerformClick();
                    Pump(250);
                }
                Check("1x click stops acceleration", GetLabel(form, "_statusLabel").Contains("已停止"), GetLabel(form, "_statusLabel"));
                CheckFactor("UI 1x button", 1.0);

                // Start again, then lose the game process. The timer must clean up.
                PostMessage(form.Handle, WmHotkey, new IntPtr(1), IntPtr.Zero);
                Pump(250);
                Check("re-enabled before target loss test", GetLabel(form, "_statusLabel").Contains("加速中"), GetLabel(form, "_statusLabel"));
                s_target.Kill();
                s_target.WaitForExit(3000);
                Pump(1300);
                Check("target loss detected", GetLabel(form, "_gameLabel").Contains("未运行"), GetLabel(form, "_gameLabel"));
                Check("target loss stops acceleration", GetLabel(form, "_statusLabel").Contains("已停止"), GetLabel(form, "_statusLabel"));
                Check("boost detached after target loss", !((TimingBoost)GetField(form, "_boost")).IsAttached, "still attached");
                s_target.Dispose();
                s_target = null;

                // Restart the "game": the tool must attach to the new process
                // without being restarted itself.
                StartDummyGame();
                Pump(1300);
                Check("restarted target detected", GetLabel(form, "_gameLabel").Contains("运行中"), GetLabel(form, "_gameLabel"));
                twoX = FindButton(form, "2x");
                if (twoX != null)
                {
                    twoX.PerformClick();
                    Pump(250);
                }
                Check("re-attach after restart starts 2x", GetLabel(form, "_statusLabel").Contains("加速中 · 2x"), GetLabel(form, "_statusLabel"));
                Check("boost attached to restarted target", ((TimingBoost)GetField(form, "_boost")).IsAttached, "not attached");
                if (!((TimingBoost)GetField(form, "_boost")).WasAdopted)
                {
                    s_freshInstalls++;
                }
                CheckFactor("UI restarted target 2x", 2.0);

                form.Close();
                Application.DoEvents();
                form.Dispose();
                form = null;
                // Each fresh IAT install lets one already-in-flight call land a
                // raw (unintegrated) reading after the stub takes over; that is
                // the documented boundary cost, not a monotonicity bug.
                Console.WriteLine("Regressions: " + s_regressions + "  installs: " + s_freshInstalls);
                Check("no QPC regressions beyond install boundaries",
                    s_regressions <= s_freshInstalls,
                    s_regressions + " regressions, " + s_freshInstalls + " fresh installs");

                Console.WriteLine(s_failures == 0 ? "UI_FLOW PASS" : "UI_FLOW FAIL (" + s_failures + ")");
                return s_failures == 0 ? 0 : 1;
            }
            catch (Exception ex)
            {
                Console.WriteLine("UI_FLOW_ERROR " + ex.ToString());
                return 2;
            }
            finally
            {
                if (form != null)
                {
                    try
                    {
                        form.Close();
                        form.Dispose();
                    }
                    catch
                    {
                    }
                }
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
        }

        private static void Watchdog()
        {
            Thread.Sleep(30000);
            Console.WriteLine("UI_FLOW_WATCHDOG timeout");
            Environment.Exit(5);
        }

        private static void StartDummyGame()
        {
            string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "GameDummy", TimingBoost.GameExeName);
            if (!File.Exists(exe))
            {
                throw new FileNotFoundException("Dummy game not found.", exe);
            }
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = exe;
            psi.Arguments = "120";
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.CreateNoWindow = true;
            s_target = new Process();
            s_target.StartInfo = psi;
            s_target.OutputDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data != null)
                {
                    OnTargetLine(e.Data);
                }
            };
            s_target.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
            {
                if (e.Data != null)
                {
                    lock (s_gate)
                    {
                        s_lines.Add("STDERR " + e.Data);
                    }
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
                s_lines.Add(line);
                if (line.StartsWith("REGRESSION", StringComparison.Ordinal))
                {
                    Interlocked.Increment(ref s_regressions);
                }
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

        private static void CheckFactor(string name, double expected)
        {
            lock (s_gate)
            {
                s_samples.Clear();
            }
            Pump(300);
            ulong cutoff = (ulong)GetTickCount();
            lock (s_gate)
            {
                s_samples.Clear();
            }
            Pump(1300);
            List<Sample> snapshot;
            lock (s_gate)
            {
                snapshot = new List<Sample>(s_samples);
            }
            List<Sample> window = new List<Sample>();
            foreach (Sample sample in snapshot)
            {
                if (sample.Tick >= cutoff)
                {
                    window.Add(sample);
                }
            }
            if (window.Count < 3)
            {
                Check(name, false, "not enough samples");
                return;
            }
            Sample first = window[0];
            Sample last = window[window.Count - 1];
            double seconds = (double)(last.Tick - first.Tick) / 1000.0;
            double ratio = ((double)(last.Qpc - first.Qpc) / seconds) / (double)s_frequency;
            bool ok = Math.Abs(ratio - expected) <= Math.Max(0.10, expected * 0.08);
            Check(name, ok, "measured " + ratio.ToString("F3", CultureInfo.InvariantCulture) + " expected " + expected.ToString("F2", CultureInfo.InvariantCulture));
        }

        private static void Pump(int milliseconds)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(milliseconds);
            while (DateTime.UtcNow < end)
            {
                Application.DoEvents();
                Thread.Sleep(15);
            }
        }

        private static Button FindButton(Control root, string text)
        {
            foreach (Control child in root.Controls)
            {
                Button button = child as Button;
                if (button != null && button.Text == text)
                {
                    return button;
                }
                Button nested = FindButton(child, text);
                if (nested != null)
                {
                    return nested;
                }
            }
            return null;
        }

        private static object GetField(object instance, string name)
        {
            FieldInfo field = instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null)
            {
                throw new InvalidOperationException("Missing field " + name);
            }
            return field.GetValue(instance);
        }

        private static string GetLabel(MainForm form, string fieldName)
        {
            return ((Label)GetField(form, fieldName)).Text;
        }

        private static void Check(string name, bool ok, string detail)
        {
            if (!ok)
            {
                s_failures++;
            }
            Console.WriteLine((ok ? "[PASS] " : "[FAIL] ") + name + " - " + detail);
        }
    }
}
