using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MicDog.Config;
using MicDog.Core.Storage;

namespace MicDog.UI.Tray
{
    public class TrayIconManager : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _contextMenu;
        private readonly System.Windows.Forms.Timer _blinkTimer;
        private readonly Icon _readyIcon;
        private readonly Icon _mutedIcon;
        private readonly Icon _noMicIcon;
        private readonly Icon _recOnIcon;
        private readonly Icon _recOffIcon;
        private bool _blinkPhase;
        private bool _isRecording;
        private bool _isMuted;
        private int _micCount = 1;
        private string _activeAppName = string.Empty;

        public event Action? ToggleMuteRequested;
        public event Action? OpenDashboardRequested;
        public event Action? ExitRequested;
        public event Action<string>? OverlayModeChanged;

        public TrayIconManager()
        {
            _readyIcon = IconGenerator.CreateReadyIcon();
            _mutedIcon = IconGenerator.CreateMutedIcon();
            _noMicIcon = IconGenerator.CreateNoMicIcon();
            _recOnIcon = IconGenerator.CreateRecordingIcon(true);
            _recOffIcon = IconGenerator.CreateRecordingIcon(false);

            _notifyIcon = new NotifyIcon
            {
                Text = AppConfig.DisplayName,
                Visible = true,
                Icon = _readyIcon
            };

            _contextMenu = BuildContextMenu();

            _blinkTimer = new System.Windows.Forms.Timer { Interval = 650 };
            _blinkTimer.Tick += OnBlinkTimerTick;

            _notifyIcon.MouseUp += OnNotifyIconMouseUp;
            _notifyIcon.DoubleClick += (s, e) => OpenDashboardRequested?.Invoke();
        }

        private void OnNotifyIconMouseUp(object? sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ToggleMuteRequested?.Invoke();
            }
            else if (e.Button == MouseButtons.Right)
            {
                ShowContextMenuAboveTaskbar();
            }
        }

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private void ShowContextMenuAboveTaskbar()
        {
            var workingArea = Screen.PrimaryScreen?.WorkingArea ?? Screen.GetWorkingArea(Cursor.Position);
            var cursorPos = Cursor.Position;
            var prefSize = _contextMenu.PreferredSize;

            int x = Math.Max(workingArea.Left + 8, Math.Min(cursorPos.X - (prefSize.Width / 2), workingArea.Right - prefSize.Width - 8));
            int y = Math.Max(workingArea.Top + 8, workingArea.Bottom - prefSize.Height - 8);

            // Standard Win32 foreground transfer so clicking outside or pressing Esc dismisses the menu
            SetForegroundWindow(_contextMenu.Handle);
            _contextMenu.Show(x, y);
            SetForegroundWindow(_contextMenu.Handle);
        }

        private ContextMenuStrip BuildContextMenu()
        {
            var menu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                ShowCheckMargin = false,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Regular)
            };

            var statusItem = new ToolStripMenuItem("Status: Ready (Safe)") { Enabled = false };
            var dashItem = new ToolStripMenuItem("Open MicDog Dashboard", null, (s, e) => OpenDashboardRequested?.Invoke()) { Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
            var muteItem = new ToolStripMenuItem("Mute All Microphones", null, (s, e) => ToggleMuteRequested?.Invoke());

            var overlaySubMenu = new ToolStripMenuItem("Screen Overlay");
            overlaySubMenu.DropDownItems.Add(new ToolStripMenuItem("Stay Visible While Recording", null, (s, e) => SetOverlayMode("Persistent")));
            overlaySubMenu.DropDownItems.Add(new ToolStripMenuItem("Auto-Dismiss (3s Notification)", null, (s, e) => SetOverlayMode("AutoDismiss")));
            overlaySubMenu.DropDownItems.Add(new ToolStripMenuItem("Disabled", null, (s, e) => SetOverlayMode("Disabled")));

            var exitItem = new ToolStripMenuItem("Exit MicDog", null, (s, e) => ExitRequested?.Invoke());

            menu.Items.Add(statusItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(dashItem);
            menu.Items.Add(muteItem);
            menu.Items.Add(overlaySubMenu);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            ApplyMenuTheme(menu);
            return menu;
        }

        public void ApplyTheme()
        {
            ApplyMenuTheme(_contextMenu);
            UpdateContextMenuText();
        }

        private static bool ResolveIsDarkTheme()
        {
            string mode = UserSettingsManager.Current.Theme;
            if (string.Equals(mode, "Dark", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(mode, "Light", StringComparison.OrdinalIgnoreCase)) return false;

            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                if (key?.GetValue("AppsUseLightTheme") is int val) return val == 0;
            }
            catch { }
            return false;
        }

        private static void ApplyMenuTheme(ContextMenuStrip menu)
        {
            bool isDark = ResolveIsDarkTheme();
            Color bg = isDark ? Color.FromArgb(24, 24, 29) : Color.FromArgb(250, 250, 252);
            Color fg = isDark ? Color.White : Color.FromArgb(24, 24, 27);
            Color exitFg = isDark ? Color.FromArgb(248, 113, 113) : Color.FromArgb(220, 38, 38);

            menu.BackColor = bg;
            menu.ForeColor = fg;
            menu.Renderer = new ToolStripProfessionalRenderer(new ModernThemeColorTable(isDark));

            foreach (ToolStripItem item in menu.Items)
            {
                if (item is ToolStripMenuItem mi)
                {
                    mi.ForeColor = mi.Text == "Exit MicDog" ? exitFg : fg;
                    foreach (ToolStripItem sub in mi.DropDownItems)
                    {
                        sub.ForeColor = fg;
                        sub.BackColor = bg;
                    }
                }
            }
        }

        private void SetOverlayMode(string mode)
        {
            UserSettingsManager.Current.OverlayMode = mode;
            UserSettingsManager.Current.EnableOverlay = (mode != "Disabled");
            UserSettingsManager.Save();
            UpdateOverlaySubMenuChecks();
            OverlayModeChanged?.Invoke(mode);
        }

        public void UpdateOverlaySubMenuChecks()
        {
            if (_contextMenu.Items.Count > 4 && _contextMenu.Items[4] is ToolStripMenuItem overlaySubMenu)
            {
                string currentMode = UserSettingsManager.Current.OverlayMode;
                foreach (ToolStripItem item in overlaySubMenu.DropDownItems)
                {
                    if (item is ToolStripMenuItem mi)
                    {
                        bool isChecked = (mi.Text?.Contains("Stay Visible") == true && currentMode == "Persistent") ||
                                         (mi.Text?.Contains("Auto-Dismiss") == true && currentMode == "AutoDismiss") ||
                                         (mi.Text?.Contains("Disabled") == true && currentMode == "Disabled");
                        mi.Text = (isChecked ? "✓ " : "   ") + mi.Text?.TrimStart('✓', ' ');
                    }
                }
            }
        }

        private static string FormatTrayTooltip(string text) =>
            text.Length <= 63 ? text : text.Substring(0, 60) + "...";

        public void UpdateState(bool isRecording, bool isMuted, int micCount, string activeApp = "")
        {
            _isRecording = isRecording;
            _isMuted = isMuted;
            _micCount = micCount;
            _activeAppName = activeApp;

            if (micCount == 0)
            {
                _blinkTimer.Stop();
                _notifyIcon.Icon = _noMicIcon;
                _notifyIcon.Text = FormatTrayTooltip($"{AppConfig.DisplayName} - No Mic Found (Disabled/Unplugged)");
            }
            else if (_isMuted)
            {
                _blinkTimer.Stop();
                _notifyIcon.Icon = _mutedIcon;
                _notifyIcon.Text = FormatTrayTooltip($"{AppConfig.DisplayName} - Microphone Muted (Click to Unmute)");
            }
            else if (_isRecording)
            {
                if (!_blinkTimer.Enabled) _blinkTimer.Start();
                _notifyIcon.Icon = _blinkPhase ? _recOnIcon : _recOffIcon;
                string appText = string.IsNullOrEmpty(activeApp) ? "Recording" : activeApp;
                _notifyIcon.Text = FormatTrayTooltip($"{AppConfig.DisplayName} - REC: {appText} (Click to Mute)");
            }
            else
            {
                _blinkTimer.Stop();
                _notifyIcon.Icon = _readyIcon;
                _notifyIcon.Text = FormatTrayTooltip($"{AppConfig.DisplayName} - Microphone Ready (Click to Mute)");
            }

            UpdateContextMenuText();
        }

        private void OnBlinkTimerTick(object? sender, EventArgs e)
        {
            if (_isRecording && !_isMuted && _micCount > 0)
            {
                _blinkPhase = !_blinkPhase;
                _notifyIcon.Icon = _blinkPhase ? _recOnIcon : _recOffIcon;
            }
        }

        private void UpdateContextMenuText()
        {
            if (_contextMenu.Items.Count < 4) return;

            if (_contextMenu.Items[0] is ToolStripMenuItem statusItem)
            {
                if (_micCount == 0)
                {
                    statusItem.Text = "Status: No Microphone Detected";
                    statusItem.ForeColor = Color.FromArgb(217, 119, 6);
                }
                else if (_isMuted)
                {
                    statusItem.Text = "Status: Microphone Muted";
                    statusItem.ForeColor = Color.FromArgb(220, 38, 38);
                }
                else if (_isRecording)
                {
                    statusItem.Text = $"Recording: {(_activeAppName.Length > 0 ? _activeAppName : "In Use")}";
                    statusItem.ForeColor = Color.FromArgb(220, 38, 38);
                }
                else
                {
                    statusItem.Text = "Status: Ready (Safe)";
                    statusItem.ForeColor = Color.FromArgb(22, 163, 74);
                }
            }

            if (_contextMenu.Items[3] is ToolStripMenuItem muteItem)
            {
                muteItem.Enabled = _micCount > 0;
                muteItem.Text = _micCount == 0
                    ? "No Microphone Available"
                    : (_isMuted ? "Unmute All Microphones" : "Mute All Microphones");
            }

            UpdateOverlaySubMenuChecks();
        }

        public void Dispose()
        {
            _blinkTimer.Stop();
            _blinkTimer.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _readyIcon.Dispose();
            _mutedIcon.Dispose();
            _noMicIcon.Dispose();
            _recOnIcon.Dispose();
            _recOffIcon.Dispose();
            _contextMenu.Dispose();
        }
    }

    internal class ModernThemeColorTable : ProfessionalColorTable
    {
        private readonly Color _bg;
        private readonly Color _border;
        private readonly Color _hover;
        private readonly Color _pressed;
        private readonly Color _sep;

        public ModernThemeColorTable(bool isDark)
        {
            _bg = isDark ? Color.FromArgb(24, 24, 29) : Color.FromArgb(250, 250, 252);
            _border = isDark ? Color.FromArgb(60, 255, 255, 255) : Color.FromArgb(215, 218, 224);
            _hover = isDark ? Color.FromArgb(45, 45, 55) : Color.FromArgb(232, 236, 243);
            _pressed = isDark ? Color.FromArgb(35, 35, 45) : Color.FromArgb(220, 226, 235);
            _sep = isDark ? Color.FromArgb(50, 255, 255, 255) : Color.FromArgb(226, 230, 236);
        }

        public override Color ToolStripDropDownBackground => _bg;
        public override Color ImageMarginGradientBegin => _bg;
        public override Color ImageMarginGradientMiddle => _bg;
        public override Color ImageMarginGradientEnd => _bg;
        public override Color MenuBorder => _border;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => _hover;
        public override Color MenuItemSelectedGradientBegin => _hover;
        public override Color MenuItemSelectedGradientEnd => _hover;
        public override Color MenuItemPressedGradientBegin => _pressed;
        public override Color MenuItemPressedGradientEnd => _pressed;
        public override Color SeparatorDark => _sep;
        public override Color SeparatorLight => Color.Transparent;
    }
}
