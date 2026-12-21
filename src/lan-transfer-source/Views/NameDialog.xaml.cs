using System.Windows;

namespace LanTransfer.Views
{
    /// <summary>
    /// Modal dialog for choosing or changing the display name. The name is exposed
    /// through <see cref="DisplayName"/> after the dialog returns true.
    /// </summary>
    public partial class NameDialog : Window
    {
        public string DisplayName { get; private set; } = string.Empty;

        public NameDialog(string initialName, bool isStartup)
        {
            InitializeComponent();

            if (!isStartup)
            {
                Title = "Change display name";
                HeadingText.Text = "Change your display name";
                SubText.Text = "Nearby devices will see the new name within a few seconds.";
                HintText.Text = "Your current transfers are not affected.";
            }

            NameBox.Text = initialName ?? string.Empty;
            NameBox.TextChanged += (_, _) => ErrorText.Visibility = Visibility.Collapsed;
            Loaded += (_, _) =>
            {
                Activate();
                NameBox.Focus();
                NameBox.SelectAll();
            };
        }

        private void Continue_Click(object sender, RoutedEventArgs e)
        {
            string name = (NameBox.Text ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                ErrorText.Visibility = Visibility.Visible;
                NameBox.Focus();
                return;
            }

            DisplayName = name;
            DialogResult = true; // closes the dialog
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
