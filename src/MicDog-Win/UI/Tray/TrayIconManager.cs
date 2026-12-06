using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MicDog.Config;
using MicDog.Core.Privacy;
using MicDog.Core.Storage;

namespace MicDog.UI.Tray
{
    public class TrayIconManager : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _contextMenu;
        private readonly System.Windows.Forms.Timer _blinkTimer;
        private Icon _readyIcon;
        private Icon _mutedIcon;
        private Icon _noMicIcon;
        private Icon _dogModeIcon;
        private readonly Icon _recOnIcon;
        private readonly Icon _recOffIcon;
        private bool _blinkPhase;
        private bool _isRecording;
        private bool _isMuted;
        private int _micCount = 1;
        private string _activeAppName = string.Empty;

        public event Action? ToggleMuteRequested;
        public event Action<ProtectionMode>? ProtectionModeChanged;
        public event Action? OpenDashboardRequested;
        public event Action? ExitRequested;
        public event Action<string>? OverlayModeChanged;
        public event Action<bool>? BlinkPhaseChanged;
        public event Action? ShowOverlayRequested;
        public event Action? HideOverlayRequested;
        public Func<(bool isVisible, bool canShow)>? QueryOverlayVisibility;

        private ToolStripMenuItem? _overlayVisibilityItem;
        private ToolStripMenuItem? _overlaySubMenu;
        private ToolStripMenuItem? _quickModeSwitchItem;
        private ToolStripMenuItem? _allowLastRequestItem;

        public TrayIconManager()
        {
            (_readyIcon, _mutedIcon, _noMicIcon) = CreateStateIcons();
            _dogModeIcon = IconGenerator.CreateDogModeIcon();
            _recOnIcon = IconGenerator.CreateRecordingIcon(true);
            _recOffIcon = IconGenerator.CreateRecordingIcon(false);

            _notifyIcon = new NotifyIcon
            {
                Text = AppConfig.DisplayName,
                Visible = true,
                Icon = _readyIcon
            };

            _contextMenu = BuildContextMenu();

            _blinkTimer = new System.Windows.Forms.Timer { Interval = 100 };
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

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private void ShowContextMenuAboveTaskbar()
        {
            var workingArea = Screen.PrimaryScreen?.WorkingArea ?? Screen.GetWorkingArea(Cursor.Position);
            var cursorPos = Cursor.Position;
            var prefSize = _contextMenu.PreferredSize;

            int x = Math.Max(workingArea.Left + 8, Math.Min(cursorPos.X - (prefSize.Width / 2), workingArea.Right - prefSize.Width - 8));
            int y = Math.Max(workingArea.Top + 8, workingArea.Bottom - prefSize.Height - 8);

            // Standard Win32 foreground transfer + Windows 11 rounded corners
            ApplyRoundedCorners(_contextMenu.Handle);
            SetForegroundWindow(_contextMenu.Handle);
            _contextMenu.Show(x, y);
            SetForegroundWindow(_contextMenu.Handle);
        }

        internal static void ApplyRoundedCorners(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return;
            try
            {
                int pref = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(handle, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref pref, sizeof(int));
            }
            catch { }
        }

        private ContextMenuStrip BuildContextMenu()
        {
            var menu = new ContextMenuStrip
            {
                ShowImageMargin = false,
                ShowCheckMargin = false,
                Padding = new Padding(4, 5, 4, 5),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Regular)
            };

            var itemPad = new Padding(6, 4, 6, 4);
            var statusItem = new ToolStripMenuItem("✓ Mic Ready to Use") { Enabled = false, Padding = itemPad };
            _allowLastRequestItem = new ToolStripMenuItem("✓ Allow (Once)", null, (s, e) => MicAccessPolicy.ApproveLastRequestedApp())
            {
                Padding = itemPad,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Visible = false
            };
            var dashItem = new ToolStripMenuItem("⚙ Dashboard", null, (s, e) => OpenDashboardRequested?.Invoke()) { Padding = itemPad };
            var muteItem = new ToolStripMenuItem("🔇 Global Mute", null, (s, e) => ToggleMuteRequested?.Invoke()) { Font = new Font("Segoe UI", 9.5f, FontStyle.Bold), Padding = itemPad };
            _quickModeSwitchItem = new ToolStripMenuItem("🐶 Switch to Dog Mode", null, (s, e) =>
            {
                bool currentlyDog = MicAccessPolicy.CurrentMode == ProtectionMode.DogMode ||
                    (MicAccessPolicy.CurrentMode == ProtectionMode.GlobalMute &&
                     string.Equals(UserSettingsManager.Current.LastNonMuteMode, ProtectionMode.DogMode.ToString(), StringComparison.OrdinalIgnoreCase));
                ProtectionModeChanged?.Invoke(currentlyDog ? ProtectionMode.Normal : ProtectionMode.DogMode);
            }) { Padding = itemPad };

            var overlaySubMenu = new ToolStripMenuItem("Screen Overlay") { Padding = itemPad };
            _overlaySubMenu = overlaySubMenu;
            overlaySubMenu.DropDownItems.Add(new ToolStripMenuItem("Stay Visible While Recording", null, (s, e) => SetOverlayMode("Persistent")) { Tag = "mode:Persistent", Padding = itemPad });
            overlaySubMenu.DropDownItems.Add(new ToolStripMenuItem("Auto-Dismiss (3s Notification)", null, (s, e) => SetOverlayMode("AutoDismiss")) { Tag = "mode:AutoDismiss", Padding = itemPad });
            overlaySubMenu.DropDownItems.Add(new ToolStripMenuItem("Disabled", null, (s, e) => SetOverlayMode("Disabled")) { Tag = "mode:Disabled", Padding = itemPad });
            overlaySubMenu.DropDownItems.Add(new ToolStripSeparator());
            overlaySubMenu.DropDownItems.Add(new ToolStripMenuItem("Detailed", null, (s, e) => SetOverlayStyle("Detailed")) { Tag = "style:Detailed", Padding = itemPad });
            overlaySubMenu.DropDownItems.Add(new ToolStripMenuItem("Compact", null, (s, e) => SetOverlayStyle("Compact")) { Tag = "style:Compact", Padding = itemPad });
            overlaySubMenu.DropDownItems.Add(new ToolStripSeparator());
            overlaySubMenu.DropDownItems.Add(new ToolStripMenuItem("Left", null, (s, e) => SetOverlayPosition(horiz: "Left")) { Tag = "h:Left", Padding = itemPad });
            overlaySubMenu.DropDownItems.Add(new ToolStripMenuItem("Center", null, (s, e) => SetOverlayPosition(horiz: "Center")) { Tag = "h:Center", Padding = itemPad });
            overlaySubMenu.DropDownItems.Add(new ToolStripMenuItem("Right", null, (s, e) => SetOverlayPosition(horiz: "Right")) { Tag = "h:Right", Padding = itemPad });
            overlaySubMenu.DropDownItems.Add(new ToolStripSeparator());
            overlaySubMenu.DropDownItems.Add(new ToolStripMenuItem("Top", null, (s, e) => SetOverlayPosition(vert: "Top")) { Tag = "v:Top", Padding = itemPad });
            overlaySubMenu.DropDownItems.Add(new ToolStripMenuItem("Bottom", null, (s, e) => SetOverlayPosition(vert: "Bottom")) { Tag = "v:Bottom", Padding = itemPad });
            if (overlaySubMenu.DropDown is ToolStripDropDown dd)
            {
                dd.Padding = new Padding(4, 5, 4, 5);
                dd.Opened += (s, e) => ApplyRoundedCorners(dd.Handle);
            }

            var exitItem = new ToolStripMenuItem("Exit MicDog", null, (s, e) => ExitRequested?.Invoke()) { Padding = itemPad };

            _overlayVisibilityItem = new ToolStripMenuItem("👁 Show Overlay", null, (s, e) =>
            {
                if (_overlayVisibilityItem?.Tag is true) HideOverlayRequested?.Invoke();
                else ShowOverlayRequested?.Invoke();
            }) { Padding = itemPad, Visible = false };

            menu.Items.Add(statusItem);
            menu.Items.Add(_allowLastRequestItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(dashItem);
            menu.Items.Add(muteItem);
            menu.Items.Add(_quickModeSwitchItem);
            menu.Items.Add(_overlayVisibilityItem);
            menu.Items.Add(overlaySubMenu);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            menu.Opening += (s, e) => UpdateOverlayVisibilityMenuItem();
            ApplyMenuTheme(menu);
            return menu;
        }

        private void UpdateOverlayVisibilityMenuItem()
        {
            if (_overlayVisibilityItem == null || QueryOverlayVisibility == null) return;
            var (isVisible, canShow) = QueryOverlayVisibility();
            if (isVisible)
            {
                _overlayVisibilityItem.Text = "✕ Hide Overlay";
                _overlayVisibilityItem.Tag = true;
                _overlayVisibilityItem.Visible = true;
            }
            else if (canShow)
            {
                _overlayVisibilityItem.Text = "👁 Show Overlay";
                _overlayVisibilityItem.Tag = false;
                _overlayVisibilityItem.Visible = true;
            }
            else
            {
                _overlayVisibilityItem.Visible = false;
            }
        }

        private static (Icon ready, Icon muted, Icon noMic) CreateStateIcons() =>
            IconGenerator.CreateStateIcons(UserSettingsManager.Current.TrayIconStyle);

        public void ReloadIcons()
        {
            var oldReady = _readyIcon;
            var oldMuted = _mutedIcon;
            var oldNoMic = _noMicIcon;

            (_readyIcon, _mutedIcon, _noMicIcon) = CreateStateIcons();
            var oldDog = _dogModeIcon;
            _dogModeIcon = IconGenerator.CreateDogModeIcon();
            UpdateState(_isRecording, _isMuted, _micCount, _activeAppName);

            oldReady.Dispose();
            oldMuted.Dispose();
            oldNoMic.Dispose();
            oldDog.Dispose();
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
            menu.Renderer = new ThemedMenuRenderer(isDark);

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

        private void SetOverlayStyle(string style)
        {
            UserSettingsManager.Current.OverlayStyle = style;
            UserSettingsManager.Save();
            UpdateOverlaySubMenuChecks();
            OverlayModeChanged?.Invoke(UserSettingsManager.Current.OverlayMode);
        }

        private void SetOverlayPosition(string? horiz = null, string? vert = null)
        {
            if (horiz != null) UserSettingsManager.Current.OverlayHorizontal = horiz;
            if (vert != null) UserSettingsManager.Current.OverlayVertical = vert;
            UserSettingsManager.Save();
            UpdateOverlaySubMenuChecks();
            OverlayModeChanged?.Invoke(UserSettingsManager.Current.OverlayMode);
        }

        public void UpdateOverlaySubMenuChecks()
        {
            if (_overlaySubMenu is ToolStripMenuItem overlaySubMenu)
            {
                string currentMode = UserSettingsManager.Current.OverlayMode;
                string currentStyle = string.IsNullOrWhiteSpace(UserSettingsManager.Current.OverlayStyle) ? AppConfig.Defaults.OverlayStyle : UserSettingsManager.Current.OverlayStyle;
                string currentH = UserSettingsManager.Current.OverlayHorizontal;
                string currentV = UserSettingsManager.Current.OverlayVertical;

                foreach (ToolStripItem item in overlaySubMenu.DropDownItems)
                {
                    if (item is ToolStripMenuItem mi && mi.Tag is string tag)
                    {
                        bool isChecked = tag.StartsWith("mode:") ? tag.Substring(5).Equals(currentMode, StringComparison.OrdinalIgnoreCase) :
                                         tag.StartsWith("style:") ? tag.Substring(6).Equals(currentStyle, StringComparison.OrdinalIgnoreCase) :
                                         tag.StartsWith("h:") ? tag.Substring(2).Equals(currentH, StringComparison.OrdinalIgnoreCase) :
                                         tag.StartsWith("v:") && tag.Substring(2).Equals(currentV, StringComparison.OrdinalIgnoreCase);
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
            else if (MicAccessPolicy.CurrentMode == ProtectionMode.GlobalMute)
            {
                _blinkTimer.Stop();
                _notifyIcon.Icon = _mutedIcon;
                _notifyIcon.Text = FormatTrayTooltip($"{AppConfig.DisplayName} - Global Mute (Kill Switch)");
            }
            else if (MicAccessPolicy.CurrentMode == ProtectionMode.DogMode && (!_isRecording || _isMuted))
            {
                _blinkTimer.Stop();
                _notifyIcon.Icon = _dogModeIcon;
                _notifyIcon.Text = FormatTrayTooltip($"{AppConfig.DisplayName} - Dog Mode Active (Guard)");
            }
            else if (_isMuted)
            {
                _blinkTimer.Stop();
                _notifyIcon.Icon = _mutedIcon;
                _notifyIcon.Text = FormatTrayTooltip($"{AppConfig.DisplayName} - Microphone Muted (Click to Unmute)");
            }
            else if (_isRecording)
            {
                _blinkPhase = (Environment.TickCount64 / 650) % 2 == 0;
                if (!_blinkTimer.Enabled) _blinkTimer.Start();
                _notifyIcon.Icon = _blinkPhase ? _recOnIcon : _recOffIcon;
                BlinkPhaseChanged?.Invoke(_blinkPhase);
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
                bool phase = (Environment.TickCount64 / 650) % 2 == 0;
                if (_blinkPhase != phase)
                {
                    _blinkPhase = phase;
                    _notifyIcon.Icon = _blinkPhase ? _recOnIcon : _recOffIcon;
                    BlinkPhaseChanged?.Invoke(_blinkPhase);
                }
            }
        }

        private void UpdateContextMenuText()
        {
            if (_contextMenu.Items.Count < 4) return;

            if (_contextMenu.Items[0] is ToolStripMenuItem statusItem)
            {
                bool isDark = ResolveIsDarkTheme();
                if (_micCount == 0)
                {
                    statusItem.Text = "⚠ No Mic Detected";
                    statusItem.ForeColor = isDark ? Color.FromArgb(251, 191, 36) : Color.FromArgb(217, 119, 6);
                }
                else if (MicAccessPolicy.CurrentMode == ProtectionMode.GlobalMute)
                {
                    statusItem.Text = "⛔ Global Mute Active";
                    statusItem.ForeColor = isDark ? Color.FromArgb(248, 113, 113) : Color.FromArgb(220, 38, 38);
                }
                else if (MicAccessPolicy.CurrentMode == ProtectionMode.DogMode)
                {
                    statusItem.Text = _isRecording && !_isMuted
                        ? $"🔴 Dog Mode: {(_activeAppName.Length > 0 ? _activeAppName : "In Use")}"
                        : "🐶 Dog Mode Active";
                    statusItem.ForeColor = isDark ? Color.FromArgb(56, 189, 248) : Color.FromArgb(2, 132, 199);
                }
                else if (_isMuted)
                {
                    statusItem.Text = "🔇 Mic Muted (Off)";
                    statusItem.ForeColor = isDark ? Color.FromArgb(251, 191, 36) : Color.FromArgb(217, 119, 6);
                }
                else if (_isRecording)
                {
                    statusItem.Text = $"🔴 Mic On: {(_activeAppName.Length > 0 ? _activeAppName : "In Use")}";
                    statusItem.ForeColor = isDark ? Color.FromArgb(248, 113, 113) : Color.FromArgb(220, 38, 38);
                }
                else
                {
                    statusItem.Text = "✓ Normal Mode Active (Mic Ready)";
                    statusItem.ForeColor = isDark ? Color.FromArgb(74, 222, 128) : Color.FromArgb(22, 163, 74);
                }
            }

            if (_allowLastRequestItem != null)
            {
                bool isDark = ResolveIsDarkTheme();
                var lastReq = MicAccessPolicy.LastRequestedApp;
                bool showRescue = MicAccessPolicy.CurrentMode == ProtectionMode.DogMode && lastReq != null;
                _allowLastRequestItem.Visible = showRescue;
                if (showRescue && lastReq != null)
                {
                    _allowLastRequestItem.Text = $"✓ Allow {lastReq.FriendlyName} (Once)";
                    _allowLastRequestItem.ForeColor = isDark ? Color.FromArgb(74, 222, 128) : Color.FromArgb(22, 163, 74);
                }
            }

            if (_contextMenu.Items[4] is ToolStripMenuItem muteItem)
            {
                muteItem.Enabled = _micCount > 0;
                string hk = string.IsNullOrWhiteSpace(UserSettingsManager.Current.MuteHotkey)
                    ? string.Empty
                    : $" ({UserSettingsManager.Current.MuteHotkey})";
                bool isGlobalMute = MicAccessPolicy.CurrentMode == ProtectionMode.GlobalMute;
                string restoreLabel = string.Equals(UserSettingsManager.Current.LastNonMuteMode, ProtectionMode.DogMode.ToString(), StringComparison.OrdinalIgnoreCase)
                    ? "Dog Mode"
                    : "Normal Mode";
                muteItem.Text = _micCount == 0
                    ? "No Mic Available"
                    : (isGlobalMute ? $"🔊 Unmute (Restore {restoreLabel}){hk}" : $"🔇 Global Mute{hk}");
            }

            if (_quickModeSwitchItem != null)
            {
                bool isDog = MicAccessPolicy.CurrentMode == ProtectionMode.DogMode ||
                    (MicAccessPolicy.CurrentMode == ProtectionMode.GlobalMute &&
                     string.Equals(UserSettingsManager.Current.LastNonMuteMode, ProtectionMode.DogMode.ToString(), StringComparison.OrdinalIgnoreCase));
                _quickModeSwitchItem.Text = isDog ? "🔔 Switch to Normal Mode" : "🐶 Switch to Dog Mode";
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
            _dogModeIcon.Dispose();
            _recOnIcon.Dispose();
            _recOffIcon.Dispose();
            _contextMenu.Dispose();
        }
    }

    internal class ThemedMenuRenderer : ToolStripProfessionalRenderer
    {
        private readonly bool _isDark;
        public ThemedMenuRenderer(bool isDark) : base(new ModernThemeColorTable(isDark)) => _isDark = isDark;

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item.Enabled && e.Item.Selected)
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                var rect = new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2);
                using var path = new System.Drawing.Drawing2D.GraphicsPath();
                int r = 5;
                path.AddArc(rect.X, rect.Y, r * 2, r * 2, 180, 90);
                path.AddArc(rect.Right - r * 2, rect.Y, r * 2, r * 2, 270, 90);
                path.AddArc(rect.Right - r * 2, rect.Bottom - r * 2, r * 2, r * 2, 0, 90);
                path.AddArc(rect.X, rect.Bottom - r * 2, r * 2, r * 2, 90, 90);
                path.CloseFigure();
                Color hover = _isDark ? Color.FromArgb(61, 61, 66) : Color.FromArgb(234, 236, 240);
                using var brush = new SolidBrush(hover);
                g.FillPath(brush, path);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            // Draw disabled status header directly so WinForms does not override ForeColor with GrayText
            if (e.Item is ToolStripMenuItem mi && !mi.Enabled)
            {
                TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, e.TextRectangle, mi.ForeColor, e.TextFormat);
                return;
            }
            base.OnRenderItemText(e);
        }
    }

    internal class ModernThemeColorTable : ProfessionalColorTable
    {
        private readonly Color _bg;
        private readonly Color _border;
        private readonly Color _sep;

        public ModernThemeColorTable(bool isDark)
        {
            _bg = isDark ? Color.FromArgb(44, 44, 44) : Color.FromArgb(249, 249, 251);
            _border = isDark ? Color.FromArgb(68, 68, 72) : Color.FromArgb(220, 223, 228);
            _sep = isDark ? Color.FromArgb(69, 69, 73) : Color.FromArgb(229, 231, 235);
        }

        public override Color ToolStripDropDownBackground => _bg;
        public override Color ImageMarginGradientBegin => _bg;
        public override Color ImageMarginGradientMiddle => _bg;
        public override Color ImageMarginGradientEnd => _bg;
        public override Color MenuBorder => _border;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => Color.Transparent;
        public override Color MenuItemSelectedGradientBegin => Color.Transparent;
        public override Color MenuItemSelectedGradientEnd => Color.Transparent;
        public override Color MenuItemPressedGradientBegin => Color.Transparent;
        public override Color MenuItemPressedGradientEnd => Color.Transparent;
        public override Color SeparatorDark => _sep;
        public override Color SeparatorLight => Color.Transparent;
    }
}
