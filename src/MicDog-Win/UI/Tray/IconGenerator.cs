using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace MicDog.UI.Tray
{
    public static class IconGenerator
    {
        public static Icon CreateIdleIcon()
        {
            return RenderBitmapToIcon(g =>
            {
                // Bold modern microphone in clean, high-contrast slate-white
                using var micBrush = new SolidBrush(Color.FromArgb(235, 235, 240));
                using var standPen = new Pen(Color.FromArgb(235, 235, 240), 3.5f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };

                // Microphone Capsule (bold filled)
                g.FillRoundedRectangle(micBrush, 9, 3, 14, 18, 7);

                // Stand U-arc
                g.DrawArc(standPen, 5, 8, 22, 16, 0, 180);

                // Stand Stem & Base
                g.DrawLine(standPen, 16, 24, 16, 29);
                g.DrawLine(standPen, 9, 29, 23, 29);
            });
        }

        public static Icon CreateRecordingIcon(bool pulsePhase)
        {
            return RenderBitmapToIcon(g =>
            {
                // Prominent Big Red Recording Dot (Industry Standard)
                if (pulsePhase)
                {
                    // Luminous outer glow halo
                    using var glowBrush = new SolidBrush(Color.FromArgb(110, 255, 59, 48));
                    g.FillEllipse(glowBrush, 2, 2, 28, 28);

                    // Vivid Core Red
                    using var coreBrush = new SolidBrush(Color.FromArgb(255, 69, 58));
                    g.FillEllipse(coreBrush, 5, 5, 22, 22);

                    // Inner bright highlight for broadcast camera aesthetic
                    using var hlBrush = new SolidBrush(Color.FromArgb(255, 140, 130));
                    g.FillEllipse(hlBrush, 9, 9, 7, 7);
                }
                else
                {
                    // Slightly dimmer phase for clean blinking cadence
                    using var dimBrush = new SolidBrush(Color.FromArgb(180, 24, 24));
                    g.FillEllipse(dimBrush, 5, 5, 22, 22);
                }
            });
        }

        public static Icon CreateMutedIcon()
        {
            return RenderBitmapToIcon(g =>
            {
                // Muted slate silhouette with bold diagonal red slash
                using var micBrush = new SolidBrush(Color.FromArgb(130, 130, 138));
                using var standPen = new Pen(Color.FromArgb(130, 130, 138), 3f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };

                g.FillRoundedRectangle(micBrush, 9, 3, 14, 18, 7);
                g.DrawArc(standPen, 5, 8, 22, 16, 0, 180);
                g.DrawLine(standPen, 16, 24, 16, 29);
                g.DrawLine(standPen, 9, 29, 23, 29);

                // Bold Red Slash
                using var slashPen = new Pen(Color.FromArgb(255, 69, 58), 4f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };
                g.DrawLine(slashPen, 4, 4, 28, 28);
            });
        }

        private static Icon RenderBitmapToIcon(Action<Graphics> drawAction)
        {
            const int size = 32;
            using var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(Color.Transparent);

                drawAction(g);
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

                SaveIcon(Path.Combine(assetsDir, "app.ico"), CreateIdleIcon());
                SaveIcon(Path.Combine(assetsDir, "tray_idle.ico"), CreateIdleIcon());
                SaveIcon(Path.Combine(assetsDir, "tray_recording.ico"), CreateRecordingIcon(true));
                SaveIcon(Path.Combine(assetsDir, "tray_muted.ico"), CreateMutedIcon());
            }
            catch { }
        }

        private static void SaveIcon(string path, Icon icon)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Create);
                icon.Save(fs);
            }
            catch { }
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
