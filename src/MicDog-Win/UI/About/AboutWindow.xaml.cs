using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Navigation;
using MicDog.Config;

namespace MicDog.UI.About
{
    public partial class AboutWindow : Window
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        public AboutWindow()
        {
            InitializeComponent();
            Loaded += OnWindowLoaded;
            BindMetadata();
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                {
                    int darkMode = 1;
                    DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
                }
            }
            catch { }
        }

        private void BindMetadata()
        {
            TxtTitle.Text = AppConfig.DisplayName;
            TxtVersion.Text = $"v{AppConfig.Version}";
            TxtDev.Text = AppConfig.Developer;
            TxtVendor.Text = AppConfig.Vendor;
            TxtLicense.Text = AppConfig.License;
            TxtUrl.Text = AppConfig.GitHubUrl;
            LnkGitHub.NavigateUri = new Uri(AppConfig.GitHubUrl);
        }

        private void OnRequestNavigate(object sender, RequestNavigateEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = e.Uri.AbsoluteUri,
                    UseShellExecute = true
                });
                e.Handled = true;
            }
            catch { }
        }

        private void OnCloseClicked(object sender, RoutedEventArgs e) => Close();
    }
}
