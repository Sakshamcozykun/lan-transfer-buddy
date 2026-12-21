using System.Collections.Specialized;
using System.Windows;
using System.Windows.Threading;
using LanTransfer.ViewModels;

namespace LanTransfer.Views
{
    /// <summary>
    /// Code-behind for MainWindow. Only view concerns live here (custom title bar
    /// buttons and auto-scrolling the activity log); everything else is handled by
    /// <see cref="MainViewModel"/>.
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _viewModel;

        public MainWindow(string displayName)
        {
            InitializeComponent();

            _viewModel = new MainViewModel(displayName);
            DataContext = _viewModel;
            _viewModel.LogEntries.CollectionChanged += LogEntries_CollectionChanged;

            Closed += (_, _) =>
            {
                _viewModel.LogEntries.CollectionChanged -= LogEntries_CollectionChanged;
                _viewModel.Shutdown();
            };
        }

        private void Minimize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void Maximize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void LogEntries_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action != NotifyCollectionChangedAction.Add) return;

            // Scroll after layout has picked up the new entry.
            Dispatcher.BeginInvoke(new System.Action(() =>
            {
                if (LogList.Items.Count > 0)
                    LogList.ScrollIntoView(LogList.Items[LogList.Items.Count - 1]);
            }), DispatcherPriority.Background);
        }
    }
}
