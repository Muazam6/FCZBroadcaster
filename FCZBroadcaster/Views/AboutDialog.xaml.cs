using System.Windows;
using System.Diagnostics;

namespace FCZBroadcaster.Views
{
    public partial class AboutDialog : Window
    {
        public AboutDialog()
        {
            InitializeComponent();
            VersionTextBlock.Text = AppConstants.VersionDisplay;
            Loaded += AboutDialog_Loaded;
        }

        private void AboutDialog_Loaded(object sender, RoutedEventArgs e)
        {
            // Find the email TextBlock and make it clickable
            var emailTextBlock = FindName("EmailTextBlock") as System.Windows.Controls.TextBlock;
            if (emailTextBlock == null)
            {
                // Try to find it in the visual tree
                emailTextBlock = FindVisualChild<System.Windows.Controls.TextBlock>(this, tb => tb.Text == "friendchatzone@outlook.com");
            }
            
            if (emailTextBlock != null)
            {
                emailTextBlock.MouseLeftButtonDown += (s, args) =>
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = "mailto:friendchatzone@outlook.com",
                            UseShellExecute = true
                        });
                    }
                    catch { /* Ignore errors */ }
                };
            }
        }

        private T? FindVisualChild<T>(DependencyObject parent, System.Func<T, bool> predicate) where T : DependencyObject
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is T t && (predicate == null || predicate(t)))
                    return t;
                var childOfChild = FindVisualChild<T>(child, predicate);
                if (childOfChild != null)
                    return childOfChild;
            }
            return null;
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
}

