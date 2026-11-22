using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;

namespace MicDog.UI.Tray
{
    public static class IconGenerator
    {
        public static Icon CreateReadyIcon() => GenerateMicIcon(Color.FromArgb(235, 235, 240), Color.FromArgb(52, 199, 89), false);
        public static Icon CreateIdleIcon() => GenerateMicIcon(Color.FromArgb(235, 235, 240), Color.Transparent, false);
        public static Icon CreateNoMicIcon() => GenerateMicIcon(Color.FromArgb(140, 140, 145), Color.FromArgb(255, 179, 64), true);
        public static Icon CreateMutedIcon() => GenerateMicIcon(Color.FromArgb(130, 130, 138), Color.FromArgb(255, 69, 58), true);

        public static Icon CreateRecordingIcon(bool pulsePhase)
        {
            return RenderBitmapToIcon(g =>
            {
                // Prominent Big Red Recording Dot (Industry Standard)
                if (pulsePhase)
                {
                    using var glowBrush = new SolidBrush(Color.FromArgb(110, 255, 59, 48));
                    g.FillEllipse(glowBrush, 2, 2, 28, 28);

                    using var coreBrush = new SolidBrush(Color.FromArgb(255, 69, 58));
                    g.FillEllipse(coreBrush, 5, 5, 22, 22);

                    using var hlBrush = new SolidBrush(Color.FromArgb(255, 140, 130));
                    g.FillEllipse(hlBrush, 9, 9, 7, 7);
                }
                else
                {
                    using var dimBrush = new SolidBrush(Color.FromArgb(180, 24, 24));
                    g.FillEllipse(dimBrush, 5, 5, 22, 22);
                }
            });
        }

        private static Icon GenerateMicIcon(Color micColor, Color badgeColor, bool isSlashed)
        {
            return RenderBitmapToIcon(g =>
            {
                using var micBrush = new SolidBrush(micColor);
                using var standPen = new Pen(micColor, 3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };

                // Microphone Capsule
                g.FillRoundedRectangle(micBrush, 9, 3, 14, 18, 7);

                // Stand U-arc
                g.DrawArc(standPen, 5, 8, 22, 16, 0, 180);
                g.DrawLine(standPen, 16, 24, 16, 29);
                g.DrawLine(standPen, 9, 29, 23, 29);

                if (isSlashed)
                {
                    using var slashPen = new Pen(badgeColor, 3.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    g.DrawLine(slashPen, 4, 4, 28, 28);
                }
                else if (badgeColor != Color.Transparent)
                {
                    // Subtle health badge at bottom-right
                    using var badgeBrush = new SolidBrush(badgeColor);
                    g.FillEllipse(badgeBrush, 21, 21, 9, 9);
                }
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

                SaveIcon(Path.Combine(assetsDir, "app.ico"), CreateReadyIcon());
                SaveIcon(Path.Combine(assetsDir, "tray_idle.ico"), CreateReadyIcon());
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
