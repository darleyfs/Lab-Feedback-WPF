using System.Windows;

namespace Lab_Feedback_WPF
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            DispatcherUnhandledException += (_, error) =>
            {
                MessageBox.Show(error.Exception.Message, "Something went wrong", MessageBoxButton.OK, MessageBoxImage.Error);
                // Without a window there is nothing to go back to, so a failed start still ends the app.
                error.Handled = MainWindow is { IsLoaded: true };
            };

            // MainWindow is created by StartupUri before OnStartup returns
            Wpf.Ui.Appearance.SystemThemeWatcher.Watch(
                MainWindow,
                Wpf.Ui.Controls.WindowBackdropType.Mica,
                true
            );
        }
    }
}
