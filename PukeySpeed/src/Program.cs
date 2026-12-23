using System;
using System.Threading;
using System.Windows.Forms;

namespace PukeySpeed
{
    internal static class Program
    {
        private const string MutexName = "PukeySpeed.SingleInstance";

        [STAThread]
        private static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnThreadException;

            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "PukeySpeed 已经在运行。\n请切换到已经打开的工具窗口。",
                        "酒鬼女神的酒诡 · 过场加速",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return 0;
                }

                try
                {
                    Application.Run(new MainForm());
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        "工具遇到未处理的错误：\n" + ex.Message,
                        "酒鬼女神的酒诡 · 过场加速",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
                finally
                {
                    try
                    {
                        mutex.ReleaseMutex();
                    }
                    catch
                    {
                    }
                }
            }
            return 0;
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            try
            {
                MessageBox.Show(
                    "工具遇到未处理的错误，将尝试安全退出：\n" + e.Exception.Message,
                    "酒鬼女神的酒诡 · 过场加速",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            catch
            {
            }
            Application.Exit();
        }
    }
}
