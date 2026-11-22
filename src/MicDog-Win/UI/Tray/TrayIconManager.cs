using System;
using System.Drawing;
using System.Windows.Forms;
using MicDog.Config;

namespace MicDog.UI.Tray
{
    public class TrayIconManager : IDisposable
    {
        private readonly NotifyIcon _notifyIcon;
        private readonly System.Windows.Forms.Timer _blinkTimer;
        private bool _blinkPhase;
        private bool _isRecording;
        private bool _isMuted;
        private string _activeAppName = string.Empty;

        public event Action? ToggleMuteRequested;
        public event Action? OpenSettingsRequested;
        public event Action? ExitRequested;

        public TrayIconManager()
        {
            _notifyIcon = new NotifyIcon
            {
                Text = AppConfig.DisplayName,
                Visible = true,
                Icon = IconGenerator.CreateIdleIcon()
            };

            _blinkTimer = new System.Windows.Forms.Timer { Interval = 600 };
            _blinkTimer.Tick += OnBlinkTimerTick;

            BuildContextMenu();
            _notifyIcon.DoubleClick += (s, e) => OpenSettingsRequested?.Invoke();
        }

        private void BuildContextMenu()
        {
            var menu = new ContextMenuStrip();

            var statusItem = new ToolStripMenuItem("Status: Idle") { Enabled = false };
            var muteItem = new ToolStripMenuItem("Mute Microphone", null, (s, e) => ToggleMuteRequested?.Invoke());
            var settingsItem = new ToolStripMenuItem("Settings...", null, (s, e) => OpenSettingsRequested?.Invoke());
            var exitItem = new ToolStripMenuItem("Exit", null, (s, e) => ExitRequested?.Invoke());

            menu.Items.Add(statusItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(muteItem);
            menu.Items.Add(settingsItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            _notifyIcon.ContextMenuStrip = menu;
        }

        public void UpdateState(bool isRecording, bool isMuted, string activeApp = "")
        {
            _isRecording = isRecording;
            _isMuted = isMuted;
            _activeAppName = activeApp;

            if (_isMuted)
            {
                _blinkTimer.Stop();
                _notifyIcon.Icon = IconGenerator.CreateMutedIcon();
                _notifyIcon.Text = $"{AppConfig.DisplayName} - Muted";
            }
            else if (_isRecording)
            {
                if (!_blinkTimer.Enabled)
                    _blinkTimer.Start();

                _notifyIcon.Icon = IconGenerator.CreateRecordingIcon(_blinkPhase);
                string appText = string.IsNullOrEmpty(activeApp) ? "In Use" : activeApp;
                _notifyIcon.Text = $"{AppConfig.DisplayName} - {appText}";
            }
            else
            {
                _blinkTimer.Stop();
                _notifyIcon.Icon = IconGenerator.CreateIdleIcon();
                _notifyIcon.Text = $"{AppConfig.DisplayName} - Idle";
            }

            UpdateContextMenuText();
        }

        private void OnBlinkTimerTick(object? sender, EventArgs e)
        {
            if (_isRecording && !_isMuted)
            {
                _blinkPhase = !_blinkPhase;
                _notifyIcon.Icon = IconGenerator.CreateRecordingIcon(_blinkPhase);
            }
        }

        private void UpdateContextMenuText()
        {
            if (_notifyIcon.ContextMenuStrip == null) return;

            var statusItem = _notifyIcon.ContextMenuStrip.Items[0] as ToolStripMenuItem;
            var muteItem = _notifyIcon.ContextMenuStrip.Items[2] as ToolStripMenuItem;

            if (statusItem != null)
            {
                if (_isMuted)
                    statusItem.Text = "Status: Microphone Muted";
                else if (_isRecording)
                    statusItem.Text = $"Active: {(_activeAppName.Length > 0 ? _activeAppName : "In Use")}";
                else
                    statusItem.Text = "Status: Idle (Mic Safe)";
            }

            if (muteItem != null)
            {
                muteItem.Text = _isMuted ? "Unmute Microphone" : "Mute Microphone";
                muteItem.Checked = _isMuted;
            }
        }

        public void Dispose()
        {
            _blinkTimer.Stop();
            _blinkTimer.Dispose();
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }
    }
}
