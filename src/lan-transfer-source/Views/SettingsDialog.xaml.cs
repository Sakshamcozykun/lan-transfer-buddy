using System;
using System.ComponentModel;
using System.IO;
using System.Windows;
using LanTransfer.Utils;

namespace LanTransfer.Views
{
    /// <summary>
    /// Modal dialog that edits the display name and theme. Theme changes preview live
    /// and are rolled back if the dialog is cancelled or closed without saving.
    /// </summary>
    public partial class SettingsDialog : Window
    {
        private readonly bool _originalDark;
        private bool _ready;

        public string DisplayName { get; private set; } = string.Empty;
        public bool DarkTheme => DarkRadio.IsChecked == true;
        public bool OriginalDarkTheme => _originalDark;
        public bool TurboMode => TurboCheck.IsChecked == true;
        public bool OriginalTurboMode { get; }

        public SettingsDialog(string initialName, bool darkTheme, bool turboMode = false)
        {
            InitializeComponent();

            _originalDark = darkTheme;
            OriginalTurboMode = turboMode;
            DisplayName = initialName ?? string.Empty;
            NameBox.Text = DisplayName;
            NameBox.TextChanged += (_, _) => ErrorText.Visibility = Visibility.Collapsed;

            LightRadio.IsChecked = !darkTheme;
            DarkRadio.IsChecked = darkTheme;
            TurboCheck.IsChecked = turboMode;

            DownloadsPathText.Text = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            SettingsFileText.Text = AppSettings.SettingsFilePath;

            _ready = true;
            Closing += OnClosing;
            Loaded += (_, _) =>
            {
                Activate();
                NameBox.Focus();
                NameBox.SelectAll();
            };
        }

        private void Theme_Checked(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;
            bool dark = DarkRadio.IsChecked == true;
            if (ThemeManager.IsDark != dark) ThemeManager.Apply(dark);
        }

        private void Save_Click(object sender, RoutedEventArgs e)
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

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void OnClosing(object? sender, CancelEventArgs e)
        {
            if (DialogResult != true && ThemeManager.IsDark != _originalDark)
                ThemeManager.Apply(_originalDark);
        }
    }
}
