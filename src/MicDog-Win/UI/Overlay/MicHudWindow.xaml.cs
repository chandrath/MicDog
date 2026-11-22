using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MediaColor = System.Windows.Media.Color;

namespace MicDog.UI.Overlay
{
    public partial class MicHudWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        private readonly DispatcherTimer _dismissTimer;
        private Storyboard? _fadeIn;
        private Storyboard? _fadeOut;

        public MicHudWindow()
        {
            InitializeComponent();

            _dismissTimer = new DispatcherTimer();
            _dismissTimer.Tick += OnDismissTimerTick;

            Loaded += OnWindowLoaded;
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            // Apply click-through and toolwindow styles
            var hwnd = new WindowInteropHelper(this).Handle;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);

            _fadeIn = (Storyboard)FindResource("FadeInStoryboard");
            _fadeOut = (Storyboard)FindResource("FadeOutStoryboard");
            if (_fadeOut != null)
            {
                _fadeOut.Completed += (s, args) => Hide();
            }

            PositionBottomRight();
        }

        public void PositionBottomRight()
        {
            var workArea = SystemParameters.WorkArea;
            Left = workArea.Right - Width - 16;
            Top = workArea.Bottom - Height - 16;
        }

        public void ShowNotification(string appName, string status, bool isMuted, int displayDurationMs = 3500)
        {
            Dispatcher.Invoke(() =>
            {
                _dismissTimer.Stop();

                TxtAppName.Text = string.IsNullOrWhiteSpace(appName) ? "Microphone" : appName;
                TxtStatus.Text = status;

                if (isMuted)
                {
                    StatusDot.Fill = new SolidColorBrush(MediaColor.FromRgb(255, 69, 58)); // Red
                }
                else
                {
                    StatusDot.Fill = new SolidColorBrush(MediaColor.FromRgb(52, 199, 89)); // Green / Amber recording dot
                }

                PositionBottomRight();
                Show();

                _fadeIn?.Begin(HudCard);

                _dismissTimer.Interval = TimeSpan.FromMilliseconds(displayDurationMs);
                _dismissTimer.Start();
            });
        }

        private void OnDismissTimerTick(object? sender, EventArgs e)
        {
            _dismissTimer.Stop();
            _fadeOut?.Begin(HudCard);
        }
    }
}
