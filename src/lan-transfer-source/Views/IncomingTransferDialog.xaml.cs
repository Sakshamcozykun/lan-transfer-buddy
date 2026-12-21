using System.Windows;

namespace LanTransfer.Views
{
    /// <summary>
    /// Modal dialog for accepting or declining an incoming file transfer.
    /// Accept is the default button (Enter); Decline / Esc cancels.
    /// Closing the window with X counts as a decline.
    /// </summary>
    public partial class IncomingTransferDialog : Window
    {
        public bool Accepted { get; private set; }

        public IncomingTransferDialog(string senderName, string fileName, string fileSize, string destinationPath)
        {
            InitializeComponent();

            SenderText.Text = $"From {senderName}";
            FileNameText.Text = fileName;
            FileSizeText.Text = $"Size: {fileSize}";
            DestinationText.Text = $"Will be saved to {destinationPath}";
            DestinationText.ToolTip = destinationPath;

            Loaded += (_, _) =>
            {
                Activate();
                AcceptButton.Focus();
            };
        }

        private void Accept_Click(object sender, RoutedEventArgs e)
        {
            Accepted = true;
            DialogResult = true;
        }

        private void Reject_Click(object sender, RoutedEventArgs e)
        {
            // IsCancel="True" closes the dialog with DialogResult=false after this handler.
            Accepted = false;
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
