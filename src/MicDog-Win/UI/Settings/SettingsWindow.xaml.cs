using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using WpfSaveFileDialog = Microsoft.Win32.SaveFileDialog;
using WpfMessageBox = System.Windows.MessageBox;
using MediaColor = System.Windows.Media.Color;
using MicDog.Config;
using MicDog.Core.Storage;
using MicDog.UI.About;
using MicDog.UI.Theme;

namespace MicDog.UI.Settings
{
    public partial class SettingsWindow : Window
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        public event Action? SettingsChanged;

        public SettingsWindow()
        {
            InitializeComponent();
            Loaded += (s, e) => ApplyTitleBarTheme(UserSettingsManager.Current.Theme);
            LoadMetadataAndSettings();
        }

        private void LoadMetadataAndSettings()
        {
            TxtAppTitle.Text = AppConfig.DisplayName;
            TxtAppMeta.Text = $"v{AppConfig.Version} by {AppConfig.Developer} • {AppConfig.Vendor} ({AppConfig.License})";

            var settings = UserSettingsManager.Current;
            ChkRunAtStartup.IsChecked = settings.RunAtStartup;
            ChkEnableAudioFeedback.IsChecked = settings.EnableAudioFeedback;
            TxtMuteHotkey.Text = settings.MuteHotkey;
            ChkAutoMuteOnIdle.IsChecked = settings.AutoMuteOnIdle;
            TxtIdleTimeout.Text = settings.AutoMuteIdleTimeoutMinutes.ToString();

            // Overlay Mode
            foreach (ComboBoxItem item in CmbOverlayMode.Items)
            {
                if (string.Equals(item.Tag?.ToString(), settings.OverlayMode, StringComparison.OrdinalIgnoreCase))
                {
                    item.IsSelected = true;
                    break;
                }
            }

            // Theme
            foreach (ComboBoxItem item in CmbTheme.Items)
            {
                if (string.Equals(item.Tag?.ToString(), settings.Theme, StringComparison.OrdinalIgnoreCase))
                {
                    item.IsSelected = true;
                    break;
                }
            }

            ApplyThemePalette(settings.Theme);
        }

        private void OnThemeSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CmbTheme.SelectedItem is ComboBoxItem item && item.Tag is string theme)
            {
                ApplyThemePalette(theme);
                ApplyTitleBarTheme(theme);
            }
        }

        private void ApplyTitleBarTheme(string theme)
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;

                bool isLight = theme.Equals("Light", StringComparison.OrdinalIgnoreCase) ||
                               (theme.Equals("System", StringComparison.OrdinalIgnoreCase) && SystemThemeWatcher.IsSystemLightTheme());

                int useDarkMode = isLight ? 0 : 1;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDarkMode, sizeof(int));
            }
            catch { }
        }

        private void ApplyThemePalette(string theme)
        {
            bool isLight = theme.Equals("Light", StringComparison.OrdinalIgnoreCase) ||
                           (theme.Equals("System", StringComparison.OrdinalIgnoreCase) && SystemThemeWatcher.IsSystemLightTheme());

            if (isLight)
            {
                Resources["WindowBgBrush"] = new SolidColorBrush(MediaColor.FromRgb(244, 244, 246));
                Resources["CardBgBrush"] = new SolidColorBrush(MediaColor.FromRgb(255, 255, 255));
                Resources["BorderBrush"] = new SolidColorBrush(MediaColor.FromArgb(50, 0, 0, 0));
                Resources["TextPrimaryBrush"] = new SolidColorBrush(MediaColor.FromRgb(24, 24, 27));
                Resources["TextSecondaryBrush"] = new SolidColorBrush(MediaColor.FromRgb(100, 100, 110));
                Resources["ButtonBgBrush"] = new SolidColorBrush(MediaColor.FromRgb(230, 230, 235));
                Resources["ButtonHoverBrush"] = new SolidColorBrush(MediaColor.FromRgb(215, 215, 222));
            }
            else
            {
                Resources["WindowBgBrush"] = new SolidColorBrush(MediaColor.FromRgb(24, 24, 27));
                Resources["CardBgBrush"] = new SolidColorBrush(MediaColor.FromRgb(32, 32, 36));
                Resources["BorderBrush"] = new SolidColorBrush(MediaColor.FromArgb(50, 255, 255, 255));
                Resources["TextPrimaryBrush"] = new SolidColorBrush(MediaColor.FromRgb(250, 250, 250));
                Resources["TextSecondaryBrush"] = new SolidColorBrush(MediaColor.FromRgb(161, 161, 170));
                Resources["ButtonBgBrush"] = new SolidColorBrush(MediaColor.FromRgb(39, 39, 42));
                Resources["ButtonHoverBrush"] = new SolidColorBrush(MediaColor.FromRgb(63, 63, 70));
            }
        }

        private void OnSaveClicked(object sender, RoutedEventArgs e)
        {
            var settings = UserSettingsManager.Current;

            if (CmbOverlayMode.SelectedItem is ComboBoxItem overlayItem && overlayItem.Tag is string overlayMode)
            {
                settings.OverlayMode = overlayMode;
                settings.EnableOverlay = overlayMode != "Disabled";
            }

            settings.RunAtStartup = ChkRunAtStartup.IsChecked == true;
            settings.EnableAudioFeedback = ChkEnableAudioFeedback.IsChecked == true;
            settings.MuteHotkey = TxtMuteHotkey.Text.Trim();
            settings.AutoMuteOnIdle = ChkAutoMuteOnIdle.IsChecked == true;

            if (int.TryParse(TxtIdleTimeout.Text, out int timeout) && timeout > 0)
            {
                settings.AutoMuteIdleTimeoutMinutes = timeout;
            }

            if (CmbTheme.SelectedItem is ComboBoxItem selectedTheme && selectedTheme.Tag is string theme)
            {
                settings.Theme = theme;
            }

            UserSettingsManager.Save();
            SettingsChanged?.Invoke();
            WpfMessageBox.Show("Settings saved and applied successfully.", AppConfig.DisplayName, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void OnCloseClicked(object sender, RoutedEventArgs e) => Hide();

        private void OnAboutHeaderClicked(object sender, RoutedEventArgs e)
        {
            var about = new AboutWindow();
            about.ShowDialog();
        }

        private void OnOpenConfigFileClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                string path = UserSettingsManager.GetConfigFilePath();
                if (!File.Exists(path)) UserSettingsManager.Save();
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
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
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                WpfMessageBox.Show($"Could not open directory: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OnCreateShortcutDialogClicked(object sender, RoutedEventArgs e)
        {
            try
            {
                string exePath = Environment.ProcessPath ?? string.Empty;
                if (string.IsNullOrEmpty(exePath))
                {
                    WpfMessageBox.Show("Cannot locate executable path.", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // Interactive choice dialog
                var result = WpfMessageBox.Show(
                    "Which shortcut would you like to create?\n\n" +
                    "• Yes: Toggle Mute (Default - toggles between muted and unmuted)\n" +
                    "• No: Force Mute (Instantly engages mute)\n" +
                    "• Cancel: Abort",
                    "Select Shortcut Type",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);

                if (result == MessageBoxResult.Cancel) return;

                string argument = result == MessageBoxResult.Yes ? "--toggle-mute" : "--mute";
                string defaultName = result == MessageBoxResult.Yes ? "MicDog - Toggle Mute" : "MicDog - Force Mute";
                string description = result == MessageBoxResult.Yes ? "Instantly toggle microphone mute" : "Instantly force microphone mute";

                var saveDialog = new WpfSaveFileDialog
                {
                    Title = "Choose where to save the MicDog shortcut",
                    Filter = "Windows Shortcut (*.lnk)|*.lnk",
                    FileName = $"{defaultName}.lnk",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
                };

                if (saveDialog.ShowDialog() == true)
                {
                    CreateShortcut(saveDialog.FileName, exePath, argument, description);
                    WpfMessageBox.Show($"Shortcut successfully created:\n{saveDialog.FileName}", "Shortcut Created", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                WpfMessageBox.Show($"Failed to create shortcut: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static void CreateShortcut(string shortcutPath, string targetPath, string arguments, string description)
        {
            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell == null) return;

            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            shortcut.TargetPath = targetPath;
            shortcut.Arguments = arguments;
            shortcut.Description = description;
            shortcut.WorkingDirectory = Path.GetDirectoryName(targetPath);
            shortcut.IconLocation = $"{targetPath},0";
            shortcut.Save();
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            e.Cancel = true;
            Hide();
        }
    }
}
