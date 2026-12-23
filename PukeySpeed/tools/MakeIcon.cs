using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

internal static class MakeIcon
{
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        GraphicsPath path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static int Main(string[] args)
    {
        string outPath = args.Length > 0 ? args[0] : "PukeySpeed.ico";
        using (Bitmap bitmap = new Bitmap(64, 64, PixelFormat.Format32bppArgb))
        {
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (GraphicsPath path = RoundedRect(new Rectangle(2, 2, 60, 60), 14))
                using (SolidBrush fill = new SolidBrush(Color.FromArgb(235, 96, 139)))
                {
                    g.FillPath(fill, path);
                }
                using (SolidBrush white = new SolidBrush(Color.White))
                {
                    PointF[] first = { new PointF(23, 18), new PointF(23, 46), new PointF(40, 32) };
                    PointF[] second = { new PointF(37, 18), new PointF(37, 46), new PointF(54, 32) };
                    g.FillPolygon(white, first);
                    g.FillPolygon(white, second);
                }
            }
            IntPtr hIcon = bitmap.GetHicon();
            try
            {
                using (Icon icon = Icon.FromHandle(hIcon))
                using (FileStream stream = File.Create(outPath))
                {
                    icon.Save(stream);
                }
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }
        Console.WriteLine("wrote " + outPath);
        return 0;
    }
}
