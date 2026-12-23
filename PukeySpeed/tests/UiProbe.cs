using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading;
using System.Windows.Forms;
using PukeySpeed;

namespace PukeySpeedTests
{
    internal static class UiProbe
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string outPath = args.Length > 0 ? args[0] : "ui-probe.png";
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            MainForm form = null;
            try
            {
                form = new MainForm();
                form.Show();
                Application.DoEvents();

                // A short wait lets the form process its first paint messages.
                DateTime end = DateTime.UtcNow.AddMilliseconds(700);
                while (DateTime.UtcNow < end)
                {
                    Application.DoEvents();
                    Thread.Sleep(20);
                }

                int width = form.Width;
                int height = form.Height;
                using (Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb))
                {
                    form.DrawToBitmap(bitmap, new Rectangle(0, 0, width, height));
                    bitmap.Save(outPath, ImageFormat.Png);
                }
                Console.WriteLine("form Size=" + form.Size.Width + "x" + form.Size.Height +
                                  " Client=" + form.ClientSize.Width + "x" + form.ClientSize.Height);
                foreach (Control control in form.Controls)
                {
                    Console.WriteLine("root " + control.GetType().Name + " bounds=" + control.Bounds);
                }
                form.Close();
                Application.DoEvents();
                form.Dispose();
                Console.WriteLine("ui probe complete: " + outPath);
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("UI_PROBE_ERROR " + ex.ToString());
                try
                {
                    if (form != null)
                    {
                        form.Close();
                        form.Dispose();
                    }
                }
                catch
                {
                }
                return 2;
            }
        }
    }
}
