using System.Windows;
using LanTransfer.ViewModels;

namespace LanTransfer.Views
{
    /// <summary>
    /// Code-behind for MainWindow. Kept minimal — all logic lives in
    /// <see cref="MainViewModel"/>.
    /// </summary>
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();

            // Prompt for display name
            string? name = null;
            while (string.IsNullOrWhiteSpace(name))
            {
                name = Microsoft.VisualBasic.Interaction.InputBox(
                    "Enter your display name:", "LAN File Transfer", "");
                if (string.IsNullOrWhiteSpace(name))
                {
                    MessageBox.Show("Display name cannot be empty.", "Error",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }

            var vm = new MainViewModel(name.Trim());
            DataContext = vm;

            Closed += (_, _) => vm.Shutdown();
        }
    }
}
