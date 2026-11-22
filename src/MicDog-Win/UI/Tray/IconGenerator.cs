using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace MicDog.UI.Tray
{
    public static class IconGenerator
    {
        public static Icon CreateIdleIcon() => GenerateIcon(Color.FromArgb(160, 160, 160), Color.Transparent, false);
        public static Icon CreateRecordingIcon(bool pulse = false) => GenerateIcon(Color.FromArgb(235, 60, 60), pulse ? Color.FromArgb(255, 120, 120) : Color.FromArgb(220, 30, 30), false);
        public static Icon CreateMutedIcon() => GenerateIcon(Color.FromArgb(120, 120, 120), Color.FromArgb(240, 50, 50), true);

        private static Icon GenerateIcon(Color micColor, Color accentColor, bool isMuted)
        {
            const int size = 32;
            using var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                // Microphone Capsule
                using var micBrush = new SolidBrush(micColor);
                g.FillRoundedRectangle(micBrush, 10, 4, 12, 16, 6);

                // Stand U-arc
                using var standPen = new Pen(micColor, 2f);
                g.DrawArc(standPen, 7, 10, 18, 12, 0, 180);

                // Stand Base
                g.DrawLine(standPen, 16, 22, 16, 27);
                g.DrawLine(standPen, 11, 27, 21, 27);

                if (isMuted)
                {
                    // Diagonal slash across the mic
                    using var slashPen = new Pen(accentColor, 3f);
                    g.DrawLine(slashPen, 5, 5, 27, 27);
                }
                else if (accentColor != Color.Transparent)
                {
                    // Recording Indicator Dot (bottom right)
                    using var dotBrush = new SolidBrush(accentColor);
                    g.FillEllipse(dotBrush, 20, 20, 10, 10);
                }
            }

            IntPtr hIcon = bmp.GetHicon();
            return Icon.FromHandle(hIcon);
        }

        public static void EnsureIconFilesExist(string assetsDir)
        {
            try
            {
                if (!Directory.Exists(assetsDir))
                    Directory.CreateDirectory(assetsDir);

                SaveIconIfMissing(Path.Combine(assetsDir, "app.ico"), CreateIdleIcon());
                SaveIconIfMissing(Path.Combine(assetsDir, "tray_idle.ico"), CreateIdleIcon());
                SaveIconIfMissing(Path.Combine(assetsDir, "tray_recording.ico"), CreateRecordingIcon());
                SaveIconIfMissing(Path.Combine(assetsDir, "tray_muted.ico"), CreateMutedIcon());
            }
            catch
            {
                // Non-fatal if filesystem is restricted
            }
        }

        private static void SaveIconIfMissing(string path, Icon icon)
        {
            if (!File.Exists(path))
            {
                using var fs = new FileStream(path, FileMode.Create);
                icon.Save(fs);
            }
        }

        private static void FillRoundedRectangle(this Graphics g, Brush brush, int x, int y, int width, int height, int radius)
        {
            using var path = new GraphicsPath();
            int diameter = radius * 2;
            path.AddArc(x, y, diameter, diameter, 180, 90);
            path.AddArc(x + width - diameter, y, diameter, diameter, 270, 90);
            path.AddArc(x + width - diameter, y + height - diameter, diameter, diameter, 0, 90);
            path.AddArc(x, y + height - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            g.FillPath(brush, path);
        }
    }
}
