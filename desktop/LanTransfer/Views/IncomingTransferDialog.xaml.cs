using System.Windows;

namespace LanTransfer.Views
{
    /// <summary>
    /// Modal dialog for accepting or rejecting an incoming file transfer.
    /// </summary>
    public partial class IncomingTransferDialog : Window
    {
        public bool Accepted { get; private set; }

        public IncomingTransferDialog(
            string senderName, string fileName, string fileSize)
        {
            InitializeComponent();
            SenderText.Text   = $"From: {senderName}";
            FileNameText.Text = $"File: {fileName}";
            FileSizeText.Text = $"Size: {fileSize}";
        }

        private void Accept_Click(object sender, RoutedEventArgs e)
        {
            Accepted = true;
            DialogResult = true;
            Close();
        }

        private void Reject_Click(object sender, RoutedEventArgs e)
        {
            Accepted = false;
            DialogResult = false;
            Close();
        }
    }
}
