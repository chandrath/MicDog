using System.Windows;
using MicDog.Core.Privacy;
using MicDog.Core.Storage;

namespace MicDog.UI.Onboarding
{
    public partial class OnboardingWindow : Window
    {
        public OnboardingWindow()
        {
            InitializeComponent();
        }

        private void OnSelectNormalMode(object sender, RoutedEventArgs e)
        {
            CompleteOnboarding(ProtectionMode.Normal);
        }

        private void OnSelectDogMode(object sender, RoutedEventArgs e)
        {
            CompleteOnboarding(ProtectionMode.DogMode);
        }

        private void CompleteOnboarding(ProtectionMode chosenMode)
        {
            UserSettingsManager.Current.HasCompletedOnboarding = true;
            MicAccessPolicy.SetMode(chosenMode);
            Close();
        }
    }
}
