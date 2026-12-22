using System.Windows;

namespace FCZBroadcaster.Views
{
    public partial class LicenseAgreementDialog : Window
    {
        public LicenseAgreementDialog()
        {
            InitializeComponent();
            LicenseVersionText.Text = AppConstants.VersionDisplay;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}

