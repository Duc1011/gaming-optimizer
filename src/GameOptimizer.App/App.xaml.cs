using System.Windows;
using System.Windows.Threading;
using GameOptimizer.Core.Safety;

namespace GameOptimizer.UI;

public partial class App : Application
{
    private bool _showingError;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) => args.SetObserved();

        if (!AdminGuard.IsAdministrator())
        {
            MessageBox.Show(
                (string)FindResource("Str.NeedAdmin"),
                (string)FindResource("Str.AppTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            Shutdown(1);
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Never crash the whole app (AI.md §6.3): report and keep running.
        e.Handled = true;
        if (_showingError)
        {
            return; // One dialog at a time; repeats while it is open are swallowed.
        }

        _showingError = true;
        try
        {
            MessageBox.Show(
                $"{FindResource("Str.UnexpectedError")}\n\n{e.Exception.Message}",
                (string)FindResource("Str.AppTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            _showingError = false;
        }
    }
}
