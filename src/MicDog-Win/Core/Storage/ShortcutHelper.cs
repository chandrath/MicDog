using System;
using System.IO;
using WpfSaveFileDialog = Microsoft.Win32.SaveFileDialog;
using WpfMessageBox = System.Windows.MessageBox;
using System.Windows;

namespace MicDog.Core.Storage
{
    public static class ShortcutHelper
    {
        public static void CreateShortcutDialog()
        {
            try
            {
                string exePath = Environment.ProcessPath ?? string.Empty;
                var res = WpfMessageBox.Show("Create Toggle Mute shortcut (Yes) or Force Mute shortcut (No)?", "Shortcut Type", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (res == MessageBoxResult.Cancel) return;

                string arg = res == MessageBoxResult.Yes ? "--toggle-mute" : "--mute";
                string defName = res == MessageBoxResult.Yes ? "MicDog - Toggle Mute" : "MicDog - Force Mute";

                var dlg = new WpfSaveFileDialog
                {
                    Title = "Save MicDog Shortcut",
                    Filter = "Windows Shortcut (*.lnk)|*.lnk",
                    FileName = $"{defName}.lnk",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
                };

                if (dlg.ShowDialog() == true)
                {
                    Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
                    if (shellType == null) return;
                    dynamic? shell = Activator.CreateInstance(shellType);
                    dynamic shortcut = shell!.CreateShortcut(dlg.FileName);
                    shortcut.TargetPath = exePath;
                    shortcut.Arguments = arg;
                    shortcut.WorkingDirectory = Path.GetDirectoryName(exePath);
                    shortcut.IconLocation = $"{exePath},0";
                    shortcut.Save();
                    WpfMessageBox.Show($"Shortcut created successfully:\n{dlg.FileName}", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                WpfMessageBox.Show($"Failed to create shortcut: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
