using System;
using System.Windows;
using AILauncher.Models;

namespace AILauncher.Views
{
    public partial class SettingsDialog : Window
    {
        public string SelectedCloseBehavior { get; private set; }

        public SettingsDialog(string currentCloseBehavior)
        {
            InitializeComponent();
            DialogSurface.SizeChanged += delegate(object sender, SizeChangedEventArgs e)
            {
                var bounds = new Rect(new Point(), e.NewSize);
                double radius = WindowOutline.CornerRadius.TopLeft;
                DialogSurface.Clip = new System.Windows.Media.RectangleGeometry(bounds, radius, radius);
            };

            if (string.Equals(currentCloseBehavior, LauncherConfig.CloseBehaviorExit, StringComparison.OrdinalIgnoreCase))
            {
                DirectExitRadio.IsChecked = true;
            }
            else
            {
                MinimizeToTrayRadio.IsChecked = true;
            }
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            SelectedCloseBehavior = DirectExitRadio.IsChecked == true
                ? LauncherConfig.CloseBehaviorExit
                : LauncherConfig.CloseBehaviorMinimizeToTray;
            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
