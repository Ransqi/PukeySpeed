using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using PukeySpeed;

namespace PukeySpeedTests
{
    /// <summary>
    /// Windowed smoke test against the real game. Shows everything in the
    /// window so it works even when launched without a visible console, and
    /// writes the log next to the exe and to %TEMP% as a fallback. It never
    /// closes or restarts the game.
    /// </summary>
    internal static class RealGameProbe
    {
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

        private static StringBuilder _log = new StringBuilder();
        private static TextBox _box;
        private static Form _form;
        private static string _exeDirLog;
        private static string _tempLog;

        [STAThread]
        private static int Main(string[] args)
        {
            int seconds = 15;
            double factor = 2.0;
            if (args.Length > 0)
            {
                int.TryParse(args[0], out seconds);
            }
            if (args.Length > 1)
            {
                double.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out factor);
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            _exeDirLog = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "realgame-probe.log");
            _tempLog = Path.Combine(Path.GetTempPath(), "realgame-probe.log");

            _form = new Form();
            _form.Text = "PukeySpeed 实机探针（不会关闭游戏）";
            _form.Size = new Size(760, 520);
            _form.StartPosition = FormStartPosition.CenterScreen;
            _form.Font = new Font("Microsoft YaHei UI", 9.5f);
            _form.BackColor = Color.FromArgb(22, 17, 25);

            _box = new TextBox();
            _box.Multiline = true;
            _box.ReadOnly = true;
            _box.ScrollBars = ScrollBars.Vertical;
            _box.Dock = DockStyle.Fill;
            _box.BackColor = Color.FromArgb(22, 17, 25);
            _box.ForeColor = Color.FromArgb(236, 228, 237);
            _box.Font = new Font("Consolas", 10f);
            _box.WordWrap = false;
            _form.Controls.Add(_box);

            int exit = 0;
            Thread worker = new Thread(delegate()
            {
                try
                {
                    Say("=== PukeySpeed real-game probe " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===");
                    Say("probe pid=" + System.Diagnostics.Process.GetCurrentProcess().Id +
                        " visible processes=" + System.Diagnostics.Process.GetProcesses().Length);
                    exit = Run(seconds, factor);
                }
                catch (Exception ex)
                {
                    Say("REALGAME_ERROR " + ex);
                    exit = 2;
                }
                Say("=== exit " + exit + " ===");
                Say("日志: " + _exeDirLog + " 以及 " + _tempLog);
            });
            worker.IsBackground = true;
            _form.Shown += delegate(object sender, EventArgs e) { worker.Start(); };
            Application.Run(_form);
            return exit;
        }

        private static int Run(int seconds, double factor)
        {
            var targets = ProcessFinder.FindTargets(TimingBoost.GameExeName);
            string discovery = "toolhelp";
            if (targets.Count == 0)
            {
                Say("Toolhelp 枚举里没有游戏，改用 PID 扫描（兼容模式）...");
                targets = ProcessFinder.FindTargetsByPidScan(TimingBoost.GameExeName);
                discovery = "pid-scan";
            }
            if (targets.Count == 0)
            {
                Say("REALGAME_NO_PROCESS: Toolhelp 和 PID 扫描都没找到 " + TimingBoost.GameExeName);
                return 3;
            }
            int pid = targets[0].Pid;
            Say("REALGAME_PID " + pid + " via=" + discovery + " candidates=" + targets.Count +
                (targets[0].ImagePath != null ? " path=" + targets[0].ImagePath : ""));

            TimingBoost boost = new TimingBoost();
            try
            {
                boost.Attach(pid);
                Say("REALGAME_ATTACHED adopted=" + (boost.WasAdopted ? "1" : "0"));

                boost.SetFactor(factor);
                Say("REALGAME_FACTOR " + boost.AppliedFactor.ToString("R", CultureInfo.InvariantCulture));

                DateTime end = DateTime.UtcNow.AddSeconds(seconds);
                int aliveChecks = 0;
                int responsiveChecks = 0;
                while (DateTime.UtcNow < end)
                {
                    Thread.Sleep(500);
                    if (!boost.IsTargetAlive())
                    {
                        Say("REALGAME_EXITED");
                        return 1;
                    }
                    aliveChecks++;
                    if (IsWindowResponsive(pid))
                    {
                        responsiveChecks++;
                    }
                    boost.UpdateHeartbeat();
                }
                Say("REALGAME_ALIVE checks=" + aliveChecks + " responsive=" + responsiveChecks);

                boost.SetFactor(1.0);
                Say("REALGAME_RESTORED " + boost.AppliedFactor.ToString("R", CultureInfo.InvariantCulture));
            }
            finally
            {
                boost.Dispose();
            }

            bool alive = ProcessFinder.IsTargetAlive(targets[0], TimingBoost.GameExeName);
            Say("REALGAME_AFTER_DISPOSE alive=" + alive + " responsive=" + (alive && IsWindowResponsive(pid)));
            return alive ? 0 : 1;
        }

        private static bool IsWindowResponsive(int pid)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                uint owner;
                GetWindowThreadProcessId(hWnd, out owner);
                if (owner == (uint)pid && IsWindowVisible(hWnd))
                {
                    found = hWnd;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            if (found == IntPtr.Zero)
            {
                return false;
            }
            IntPtr result;
            return SendMessageTimeout(found, 0, IntPtr.Zero, IntPtr.Zero, 0x0003, 500, out result) != IntPtr.Zero;
        }

        private static void Say(string line)
        {
            string stamped = DateTime.Now.ToString("HH:mm:ss.fff") + " " + line;
            AppendLog(stamped);
            try
            {
                _form.BeginInvoke((MethodInvoker)delegate()
                {
                    _box.AppendText(stamped + Environment.NewLine);
                });
            }
            catch
            {
            }
        }

        private static void AppendLog(string line)
        {
            string chunk = line + Environment.NewLine;
            try
            {
                File.AppendAllText(_exeDirLog, chunk, Encoding.UTF8);
            }
            catch
            {
            }
            try
            {
                File.AppendAllText(_tempLog, chunk, Encoding.UTF8);
            }
            catch
            {
            }
        }
    }
}
