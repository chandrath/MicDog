using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MicDog.Config;
using Brush = System.Drawing.Brush;
using Size = System.Drawing.Size;
using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;
using Color = System.Drawing.Color;
using Pen = System.Drawing.Pen;

namespace MicDog.UI.Tray
{
    public static class IconGenerator
    {
        private const string OverlayMicPathData =
            "M12,14 A3,3 0 0,0 15,11 V5 A3,3 0 0,0 9,5 V11 A3,3 0 0,0 12,14 Z " +
            "M17,11 A5,5 0 0,1 7,11 H5 A7,7 0 0,0 11,17.92 V21 H13 V17.92 A7,7 0 0,0 19,11 H17 Z";

        // 24x24 SVG dog-head guard silhouette (ears, head, snout)
        private const string DogModePathData =
            "M5,3 L9.2,7.2 A7.5,7.5 0 0,1 14.8,7.2 L19,3 L20.5,9.5 C21,11.5 21,14.5 19.2,17.2 " +
            "C17.5,19.8 14.8,21 12,21 C9.2,21 6.5,19.8 4.8,17.2 C3,14.5 3,11.5 3.5,9.5 Z " +
            "M8.5,12.5 A1.2,1.2 0 1,0 8.5,14.9 A1.2,1.2 0 1,0 8.5,12.5 Z " +
            "M15.5,12.5 A1.2,1.2 0 1,0 15.5,14.9 A1.2,1.2 0 1,0 15.5,12.5 Z " +
            "M10.5,16.2 L13.5,16.2 L12,18 Z";

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        private static string IconsDir => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Icons");

        public static Icon CreateReadyIcon() => LoadIconOrFallback(AppConfig.Icons.TrayReady, AppConfig.Icons.AppIcon) ?? GenerateMicIcon(Color.FromArgb(235, 235, 240), Color.FromArgb(52, 199, 89), false);
        public static Icon CreateIdleIcon() => CreateReadyIcon();
        public static Icon CreateNoMicIcon() => LoadIconOrFallback(AppConfig.Icons.TrayUnavailable) ?? GenerateMicIcon(Color.FromArgb(140, 140, 145), Color.FromArgb(255, 179, 64), true);
        public static Icon CreateMutedIcon() => LoadIconOrFallback(AppConfig.Icons.TrayMuted) ?? GenerateMicIcon(Color.FromArgb(130, 130, 138), Color.FromArgb(255, 69, 58), true);

        public static Icon CreateOverlayReadyIcon() => RenderOverlayVectorToIcon(WpfColor.FromRgb(34, 197, 94), isSlashed: false, showWarningBadge: false);
        public static Icon CreateOverlayMutedIcon() => RenderOverlayVectorToIcon(WpfColor.FromRgb(239, 68, 68), isSlashed: true, showWarningBadge: false);
        public static Icon CreateOverlayNoMicIcon() => RenderOverlayVectorToIcon(WpfColor.FromRgb(245, 158, 11), isSlashed: false, showWarningBadge: true);
        public static Icon CreateDogModeIcon() => LoadIconOrFallback(AppConfig.Icons.TrayDogMode) ?? RenderDogVectorToIcon(WpfColor.FromRgb(56, 189, 248));

        public static ImageSource CreateOverlayDogImageSource()
        {
            var png = LoadBitmapImageSource(AppConfig.Icons.OverlayDogMode);
            if (png != null) return png;

            using var icon = CreateDogModeIcon();
            return ToImageSource(icon);
        }

        private static ImageSource? LoadBitmapImageSource(string relativeOrFullPath)
        {
            try
            {
                string path = Path.IsPathRooted(relativeOrFullPath)
                    ? relativeOrFullPath
                    : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, relativeOrFullPath);
                if (File.Exists(path))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(path, UriKind.Absolute);
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
            }
            catch { }
            return null;
        }

        public static ImageSource? CreateOverlayClassicReadySource() =>
            LoadBitmapImageSource(AppConfig.Icons.OverlayClassicReady);

        public static ImageSource? CreateOverlayClassicMutedSource() =>
            LoadBitmapImageSource(AppConfig.Icons.OverlayClassicMuted);

        public static ImageSource? CreateOverlayClassicNoMicSource() =>
            LoadBitmapImageSource(AppConfig.Icons.OverlayClassicNoMic);

        public static (Icon ready, Icon muted, Icon noMic) CreateStateIcons(string? style)
        {
            bool useMinimal = string.Equals(style, "Minimal", StringComparison.OrdinalIgnoreCase);
            return useMinimal
                ? (CreateOverlayReadyIcon(), CreateOverlayMutedIcon(), CreateOverlayNoMicIcon())
                : (CreateReadyIcon(), CreateMutedIcon(), CreateNoMicIcon());
        }

        public static ImageSource ToImageSource(Icon icon)
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            return src;
        }

        private static Icon RenderOverlayVectorToIcon(WpfColor micColor, bool isSlashed, bool showWarningBadge)
        {
            const int size = 32;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                // Scale the 24x24 overlay vector (mic bounds X:5..19, Y:2..21) to fill 32x32 cleanly
                var transform = new TransformGroup();
                transform.Children.Add(new TranslateTransform(-12.0, -11.5));
                transform.Children.Add(new ScaleTransform(1.42, 1.42));
                transform.Children.Add(new TranslateTransform(16.0, 16.0));
                dc.PushTransform(transform);

                var micBrush = new SolidColorBrush(micColor);
                micBrush.Freeze();
                var geometry = Geometry.Parse(OverlayMicPathData);
                dc.DrawGeometry(micBrush, null, geometry);

                if (isSlashed)
                {
                    var slashPen = new WpfPen(micBrush, 2.5)
                    {
                        StartLineCap = PenLineCap.Round,
                        EndLineCap = PenLineCap.Round
                    };
                    slashPen.Freeze();
                    dc.DrawLine(slashPen, new WpfPoint(4, 4), new WpfPoint(20, 20));
                }

                if (showWarningBadge)
                {
                    var badgeBg = new SolidColorBrush(WpfColor.FromRgb(245, 158, 11));
                    var badgeStroke = new WpfPen(new SolidColorBrush(WpfColor.FromRgb(18, 20, 32)), 1.2);
                    badgeBg.Freeze();
                    badgeStroke.Freeze();
                    dc.DrawEllipse(badgeBg, badgeStroke, new WpfPoint(18.5, 5.5), 4.5, 4.5);
                }

                dc.Pop();
            }

            return RenderDrawingVisualToIcon(visual, size);
        }

        private static Icon RenderDogVectorToIcon(WpfColor dogColor)
        {
            const int size = 32;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var transform = new TransformGroup();
                transform.Children.Add(new TranslateTransform(-12.0, -12.0));
                transform.Children.Add(new ScaleTransform(1.38, 1.38));
                transform.Children.Add(new TranslateTransform(16.0, 16.0));
                dc.PushTransform(transform);

                var brush = new SolidColorBrush(dogColor);
                brush.Freeze();
                var geometry = Geometry.Parse(DogModePathData);
                dc.DrawGeometry(brush, null, geometry);
                dc.Pop();
            }

            return RenderDrawingVisualToIcon(visual, size);
        }

        private static Icon RenderDrawingVisualToIcon(DrawingVisual visual, int size)
        {
            var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);

            int stride = size * 4;
            byte[] pixels = new byte[size * stride];
            rtb.CopyPixels(pixels, stride, 0);

            using var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.WriteOnly, bmp.PixelFormat);
            Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            bmp.UnlockBits(data);

            IntPtr hIcon = bmp.GetHicon();
            try
            {
                using var temp = Icon.FromHandle(hIcon);
                return (Icon)temp.Clone();
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }

        private static Icon? LoadIconOrFallback(params string[] fileNamesOrPaths)
        {
            foreach (var entry in fileNamesOrPaths)
            {
                if (string.IsNullOrWhiteSpace(entry)) continue;
                try
                {
                    string path = Path.IsPathRooted(entry)
                        ? entry
                        : (entry.Contains('\\') || entry.Contains('/')
                            ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, entry)
                            : Path.Combine(IconsDir, entry));
                    if (File.Exists(path))
                    {
                        using var ico = new Icon(path, System.Windows.Forms.SystemInformation.SmallIconSize);
                        return (Icon)ico.Clone();
                    }
                }
                catch { }
            }
            return null;
        }

        public static Icon CreateRecordingIcon(bool pulsePhase)
        {
            return RenderBitmapToIcon(g =>
            {
                // Prominent Big Red Recording Dot (Full tray footprint matching neighbor icons)
                if (pulsePhase)
                {
                    using var glowBrush = new SolidBrush(Color.FromArgb(90, 255, 45, 45));
                    g.FillEllipse(glowBrush, 0, 0, 32, 32);

                    using var coreBrush = new SolidBrush(Color.FromArgb(255, 255, 45, 45));
                    g.FillEllipse(coreBrush, 2, 2, 28, 28);

                    using var hlBrush = new SolidBrush(Color.FromArgb(190, 255, 255, 255));
                    g.FillEllipse(hlBrush, 9, 6, 11, 5);
                }
                else
                {
                    using var dimBrush = new SolidBrush(Color.FromArgb(255, 115, 16, 16));
                    g.FillEllipse(dimBrush, 2, 2, 28, 28);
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

                SaveIfMissing(Path.Combine(assetsDir, "app.ico"), () => SaveIcon(Path.Combine(assetsDir, "app.ico"), CreateReadyIcon()));
                SaveIfMissing(Path.Combine(assetsDir, "tray_ready.ico"), () => SaveIcon(Path.Combine(assetsDir, "tray_ready.ico"), CreateReadyIcon()));
                SaveIfMissing(Path.Combine(assetsDir, "tray_recording.ico"), () => SaveIcon(Path.Combine(assetsDir, "tray_recording.ico"), CreateRecordingIcon(true)));
                SaveIfMissing(Path.Combine(assetsDir, "tray_muted.ico"), () => SaveIcon(Path.Combine(assetsDir, "tray_muted.ico"), CreateMutedIcon()));
                SaveIfMissing(Path.Combine(assetsDir, "tray_unavailable.ico"), () => SaveIcon(Path.Combine(assetsDir, "tray_unavailable.ico"), CreateNoMicIcon()));

                string statusDir = Path.Combine(assetsDir, "Status");
                if (!Directory.Exists(statusDir))
                    Directory.CreateDirectory(statusDir);

                SaveIfMissing(Path.Combine(statusDir, "status_ready.png"), () => SaveStatusPng(Path.Combine(statusDir, "status_ready.png"), 144, Color.FromArgb(240, 240, 245), Color.FromArgb(52, 199, 89), false, false, false));
                SaveIfMissing(Path.Combine(statusDir, "status_recording.png"), () => SaveStatusPng(Path.Combine(statusDir, "status_recording.png"), 144, Color.FromArgb(240, 240, 245), Color.FromArgb(255, 69, 58), false, true, true));
                SaveIfMissing(Path.Combine(statusDir, "status_recording_dim.png"), () => SaveStatusPng(Path.Combine(statusDir, "status_recording_dim.png"), 144, Color.FromArgb(240, 240, 245), Color.FromArgb(180, 24, 24), false, true, false));
                SaveIfMissing(Path.Combine(statusDir, "status_muted.png"), () => SaveStatusPng(Path.Combine(statusDir, "status_muted.png"), 144, Color.FromArgb(160, 160, 168), Color.FromArgb(255, 69, 58), true, false, false));
                SaveIfMissing(Path.Combine(statusDir, "status_nomic.png"), () => SaveStatusPng(Path.Combine(statusDir, "status_nomic.png"), 144, Color.FromArgb(140, 140, 145), Color.FromArgb(255, 179, 64), true, false, false));

                // Stream Deck manifest action and plugin icons
                SaveIfMissing(Path.Combine(assetsDir, "pluginIcon.png"), () => SaveStatusPng(Path.Combine(assetsDir, "pluginIcon.png"), 56, Color.FromArgb(240, 240, 245), Color.FromArgb(52, 199, 89), false, false, false));
                SaveIfMissing(Path.Combine(assetsDir, "actionIcon.png"), () => SaveStatusPng(Path.Combine(assetsDir, "actionIcon.png"), 40, Color.FromArgb(240, 240, 245), Color.FromArgb(52, 199, 89), false, false, false));
            }
            catch { }
        }

        private static void SaveIfMissing(string path, Action saveAction)
        {
            if (!File.Exists(path)) saveAction();
        }

        public static Bitmap GenerateStatusBitmap(int size, Color micColor, Color badgeColor, bool isSlashed, bool isRecording, bool pulsePhase)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.Clear(Color.Transparent);

                float scale = size / 32f;

                if (isRecording)
                {
                    // Super big recording tally light (studio style) - No mic obstruction
                    float cx = 16f * scale;
                    float cy = 13.5f * scale; // slightly above vertical center to allow bottom app title
                    float radius = 10f * scale; // large bold circle (diameter 20 on 32 grid)

                    if (pulsePhase)
                    {
                        // Outer soft glow
                        using var outerGlow = new SolidBrush(Color.FromArgb(70, 255, 30, 30));
                        g.FillEllipse(outerGlow, cx - radius - 3.5f * scale, cy - radius - 3.5f * scale, (radius + 3.5f * scale) * 2, (radius + 3.5f * scale) * 2);

                        using var midGlow = new SolidBrush(Color.FromArgb(140, 255, 45, 45));
                        g.FillEllipse(midGlow, cx - radius - 1.5f * scale, cy - radius - 1.5f * scale, (radius + 1.5f * scale) * 2, (radius + 1.5f * scale) * 2);

                        // Bright vibrant red core
                        using var coreBrush = new SolidBrush(Color.FromArgb(255, 255, 45, 45));
                        g.FillEllipse(coreBrush, cx - radius, cy - radius, radius * 2, radius * 2);

                        // Studio tally highlight (soft specular reflection)
                        using var highlightBrush = new SolidBrush(Color.FromArgb(190, 255, 255, 255));
                        g.FillEllipse(highlightBrush, cx - 4f * scale, cy - 7f * scale, 8f * scale, 3.5f * scale);
                    }
                    else
                    {
                        // Dim dark red state
                        using var dimBrush = new SolidBrush(Color.FromArgb(255, 95, 12, 12));
                        g.FillEllipse(dimBrush, cx - radius, cy - radius, radius * 2, radius * 2);

                        using var dimInner = new SolidBrush(Color.FromArgb(255, 55, 6, 6));
                        g.FillEllipse(dimInner, cx - radius * 0.7f, cy - radius * 0.7f, radius * 1.4f, radius * 1.4f);
                    }
                }
                else
                {
                    using var micBrush = new SolidBrush(micColor);
                    using var standPen = new Pen(micColor, 3f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };

                    // Microphone Capsule
                    FillRoundedRectangle(g, micBrush, (int)(9 * scale), (int)(3 * scale), (int)(14 * scale), (int)(18 * scale), (int)(7 * scale));

                    // Stand U-arc
                    g.DrawArc(standPen, 5 * scale, 8 * scale, 22 * scale, 16 * scale, 0, 180);
                    g.DrawLine(standPen, 16 * scale, 24 * scale, 16 * scale, 29 * scale);
                    g.DrawLine(standPen, 9 * scale, 29 * scale, 23 * scale, 29 * scale);

                    if (isSlashed)
                    {
                        using var slashPen = new Pen(badgeColor, 3.5f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                        g.DrawLine(slashPen, 4 * scale, 4 * scale, 28 * scale, 28 * scale);
                    }
                    else if (badgeColor != Color.Transparent)
                    {
                        using var badgeBrush = new SolidBrush(badgeColor);
                        g.FillEllipse(badgeBrush, 20 * scale, 20 * scale, 9 * scale, 9 * scale);
                    }
                }
            }
            return bmp;
        }

        private static void SaveStatusPng(string path, int size, Color micColor, Color badgeColor, bool isSlashed, bool isRecording, bool pulsePhase)
        {
            try
            {
                using var bmp = GenerateStatusBitmap(size, micColor, badgeColor, isSlashed, isRecording, pulsePhase);
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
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
