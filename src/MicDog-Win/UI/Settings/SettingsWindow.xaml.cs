using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using WpfMessageBox = System.Windows.MessageBox;
using MicDog.Config;
using MicDog.Core.Storage;

namespace MicDog.UI.Settings
{
    public partial class SettingsWindow : Window
    {
        public event Action? SettingsChanged;

        public SettingsWindow()
        {
            InitializeComponent();
            LoadMetadataAndSettings();
        }

        private void LoadMetadataAndSettings()
        {
            TxtAppTitle.Text = AppConfig.DisplayName;
            TxtAppMeta.Text = $"v{AppConfig.Version} by {AppConfig.Developer} • {AppConfig.Vendor}";
            TxtCopyright.Text = AppConfig.Copyright;

            var settings = UserSettingsManager.Current;
            ChkEnableOverlay.IsChecked = settings.EnableOverlay;
            ChkRunAtStartup.IsChecked = settings.RunAtStartup;
            ChkEnableAudioFeedback.IsChecked = settings.EnableAudioFeedback;
            TxtMuteHotkey.Text = settings.MuteHotkey;
            ChkAutoMuteOnIdle.IsChecked = settings.AutoMuteOnIdle;
            TxtIdleTimeout.Text = settings.AutoMuteIdleTimeoutMinutes.ToString();

            foreach (ComboBoxItem item in CmbTheme.Items)
            {
                if (string.Equals(item.Content?.ToString(), settings.Theme, StringComparison.OrdinalIgnoreCase))
                {
                    item.IsSelected = true;
                    break;
                }
            }
        }

        private void OnSaveClicked(object sender, RoutedEventArgs e)
        {
            var settings = UserSettingsManager.Current;
            settings.EnableOverlay = ChkEnableOverlay.IsChecked == true;
            settings.RunAtStartup = ChkRunAtStartup.IsChecked == true;
            settings.EnableAudioFeedback = ChkEnableAudioFeedback.IsChecked == true;
            settings.MuteHotkey = TxtMuteHotkey.Text.Trim();
            settings.AutoMuteOnIdle = ChkAutoMuteOnIdle.IsChecked == true;

            if (int.TryParse(TxtIdleTimeout.Text, out int timeout) && timeout > 0)
            {
                settings.AutoMuteIdleTimeoutMinutes = timeout;
            }

            if (CmbTheme.SelectedItem is ComboBoxItem selectedTheme)
            {
                settings.Theme = selectedTheme.Content?.ToString() ?? "System";
            }

            UserSettingsManager.Save();
            SettingsChanged?.Invoke();
            WpfMessageBox.Show("Settings saved and applied successfully.", AppConfig.DisplayName, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void OnCloseClicked(object sender, RoutedEventArgs e)
        {
            Hide();
        }

        private void OnOpenConfigFileClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                string path = UserSettingsManager.GetConfigFilePath();
                if (!File.Exists(path))
                {
                    UserSettingsManager.Save();
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                WpfMessageBox.Show($"Could not open config file: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnOpenConfigFolderClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                string dir = UserSettingsManager.GetConfigDirPath();
                if (!Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = dir,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                WpfMessageBox.Show($"Could not open directory: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnCreateDesktopShortcutClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string shortcutPath = Path.Combine(desktop, $"{AppConfig.DisplayName} Toggle Mute.lnk");
                string exePath = Environment.ProcessPath ?? string.Empty;

                if (string.IsNullOrEmpty(exePath))
                {
                    WpfMessageBox.Show("Cannot locate executable path.", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                CreateShortcut(shortcutPath, exePath, "--toggle-mute", "Instantly toggle microphone mute");
                WpfMessageBox.Show($"Shortcut created on your Desktop:\n{shortcutPath}", "Shortcut Created", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                WpfMessageBox.Show($"Failed to create shortcut: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static void CreateShortcut(string shortcutPath, string targetPath, string arguments, string description)
        {
            // Use WScript.Shell dynamically without requiring hard COM references
            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;

            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell == null) return;

            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            shortcut.TargetPath = targetPath;
            shortcut.Arguments = arguments;
            shortcut.Description = description;
            shortcut.WorkingDirectory = Path.GetDirectoryName(targetPath);
            shortcut.Save();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // Minimize/hide rather than closing the whole app
            e.Cancel = true;
            Hide();
        }
    }
}
