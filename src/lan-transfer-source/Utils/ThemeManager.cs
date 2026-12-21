using System;
using System.Windows;

namespace LanTransfer.Utils
{
    /// <summary>
    /// Swaps the application theme dictionary (Windows XP light / minimal dark) at
    /// runtime. All styles and views reference brushes with DynamicResource so the
    /// whole UI (including open windows) updates in place.
    /// </summary>
    public static class ThemeManager
    {
        public static bool IsDark { get; private set; }

        private static readonly Uri LightUri =
            new("pack://application:,,,/LanTransfer;component/Themes/Light.xaml", UriKind.Absolute);

        private static readonly Uri DarkUri =
            new("pack://application:,,,/LanTransfer;component/Themes/Dark.xaml", UriKind.Absolute);

        public static void Apply(bool dark)
        {
            var app = Application.Current;
            if (app != null)
            {
                var dictionary = new ResourceDictionary { Source = dark ? DarkUri : LightUri };
                var merged = app.Resources.MergedDictionaries;
                if (merged.Count == 0) merged.Add(dictionary);
                else merged[0] = dictionary;
            }

            IsDark = dark;
        }

        /// <summary>Flips the theme and returns the new state (true = dark).</summary>
        public static bool Toggle()
        {
            Apply(!IsDark);
            return IsDark;
        }
    }
}
