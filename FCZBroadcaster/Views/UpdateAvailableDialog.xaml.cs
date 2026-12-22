using System.Windows;
using FCZBroadcaster.Models;

namespace FCZBroadcaster.Views
{
    public partial class UpdateAvailableDialog : Window
    {
        public bool OpenStore { get; private set; }
        public bool SkipThisVersion { get; private set; }

        public UpdateAvailableDialog(UpdateCheckResult result)
        {
            InitializeComponent();
            TitleText.Text = result.Title;
            BodyText.Text =
                $"Version {result.LatestVersion} is available (you have {result.CurrentVersion}).\n" +
                (string.IsNullOrWhiteSpace(result.Notes)
                    ? "A new release is on the Microsoft Store."
                    : result.Notes);
        }

        private void UpdateNow_Click(object sender, RoutedEventArgs e)
        {
            OpenStore = true;
            DialogResult = true;
            Close();
        }

        private void Later_Click(object sender, RoutedEventArgs e)
        {
            SkipThisVersion = true;
            DialogResult = false;
            Close();
        }
    }
}
