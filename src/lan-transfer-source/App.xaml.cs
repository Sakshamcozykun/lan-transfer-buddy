using System;
using System.Windows;
using System.Windows.Threading;
using LanTransfer.Utils;
using LanTransfer.Views;

namespace LanTransfer
{
    /// <summary>
    /// Application entry point. Shows the display-name dialog first (unless a name
    /// is supplied with <c>--name &lt;name&gt;</c>), then opens the main window.
    /// </summary>
    public partial class App : Application
    {
        private const int MaxNameLength = 32;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Until the main window is shown, do not let the closing name dialog end the app.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            DispatcherUnhandledException += OnUnhandledException;

            // Apply the remembered theme (Windows XP light by default, minimal dark optional).
            ThemeManager.Apply(AppSettings.LoadDarkTheme());

            string? nameArg = ParseNameArgument(e.Args);
            string defaultName = nameArg
                ?? AppSettings.LoadDisplayName()
                ?? Environment.UserName
                ?? string.Empty;
            defaultName = (defaultName ?? string.Empty).Trim();
            if (defaultName.Length == 0) defaultName = "User";
            if (defaultName.Length > MaxNameLength) defaultName = defaultName.Substring(0, MaxNameLength);

            string displayName;
            if (nameArg != null)
            {
                displayName = defaultName;
            }
            else
            {
                var dialog = new NameDialog(defaultName, isStartup: true);
                if (dialog.ShowDialog() != true)
                {
                    Shutdown();
                    return;
                }
                displayName = dialog.DisplayName;
            }

            AppSettings.SaveDisplayName(displayName);

            var window = new MainWindow(displayName);
            MainWindow = window;
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            window.Show();
        }

        private static string? ParseNameArgument(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i];
                if (arg.StartsWith("--name=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = arg.Substring("--name=".Length).Trim().Trim('"');
                    if (value.Length > 0) return value;
                }
                else if (string.Equals(arg, "--name", StringComparison.OrdinalIgnoreCase) &&
                         i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    return args[i + 1].Trim().Trim('"');
                }
            }
            return null;
        }

        private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show(
                $"Something unexpected went wrong:\n\n{e.Exception.Message}",
                "LAN Transfer Buddy", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }
}
