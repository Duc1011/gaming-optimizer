using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using GameOptimizer.Core.Engine;
using GameOptimizer.Core.Safety;
using GameOptimizer.UI.ViewModels;

namespace GameOptimizer.UI;

public partial class App : Application
{
    // One instance per user session: a second launch (shortcut, Start menu) just brings the running one to the front,
    // so two Gaming Boost loops never fight over process priorities.
    private const string InstanceMutexName = @"Local\GameOptimizer.1Click.Instance";
    private const string ShowSignalName = @"Local\GameOptimizer.1Click.Show";

    private bool _showingError;
    private Mutex? _instanceMutex;
    private EventWaitHandle? _showSignal;
    private RegisteredWaitHandle? _showWait;
    private TrayIcon? _tray;
    private MainWindow? _window;
    private bool _shutdownRequested;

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

        _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            SignalRunningInstance();
            _instanceMutex.Dispose();
            _instanceMutex = null;
            Shutdown(0);
            return;
        }

        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(
            _showSignal,
            (_, _) => Dispatcher.BeginInvoke(new Action(ShowMainWindow)),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        var window = new MainWindow();
        _window = window;
        MainWindow = window;
        window.Closed += (_, _) => RequestShutdown();
        window.HiddenToTray += (_, _) =>
        {
            if (window.ViewModel.ConsumeTrayHint())
            {
                _tray?.ShowHint(Text("Str.Tray.HintTitle"), Text("Str.Tray.HintText"));
            }
        };

        _tray = new TrayIcon(Text("Str.Tray.Tooltip"), Text("Str.Tray.Open"), Text("Str.Tray.Boost"), Text("Str.Tray.Exit"));
        _tray.OpenRequested += (_, _) => ShowMainWindow();
        _tray.BoostToggleRequested += (_, _) => window.ViewModel.ToggleBoostFromTray();
        _tray.ExitRequested += (_, _) =>
        {
            if (window.TryExitApp())
            {
                RequestShutdown();
            }
        };
        window.ViewModel.PropertyChanged += OnViewModelChanged;
        window.ViewModel.ThermalAlertRaised += (_, alert) => _tray?.ShowWarning(alert.Title, alert.Message);
        _tray.SetBoost(window.ViewModel.IsBoostOn, window.ViewModel.IsIdle);
        _tray.SetExitEnabled(window.ViewModel.IsIdle);

        SessionEnding += (_, _) => window.PrepareForSessionEnd();

        if (AutoStartTask.IsTrayLaunch(e.Args))
        {
            window.StartHidden();
        }
        else
        {
            window.Show();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Safety net: ensures GamingBoostService.Stop() and SaveState() always run (e.g. --tray exit without ever showing window).
        _window?.PrepareForSessionEnd();
        _tray?.Dispose();
        _showWait?.Unregister(null);
        _showSignal?.Dispose();
        if (_instanceMutex is not null)
        {
            try
            {
                _instanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not owned by this thread any more; disposing releases the handle.
            }

            _instanceMutex.Dispose();
        }

        base.OnExit(e);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_window is not null && e.PropertyName is nameof(MainViewModel.IsBoostOn) or nameof(MainViewModel.IsIdle))
        {
            _tray?.SetBoost(_window.ViewModel.IsBoostOn, _window.ViewModel.IsIdle);
            _tray?.SetExitEnabled(_window.ViewModel.IsIdle);
        }
    }

    private void ShowMainWindow() => _window?.ShowFromTray();

    private void RequestShutdown()
    {
        if (_shutdownRequested)
        {
            return;
        }

        _shutdownRequested = true;
        Shutdown();
    }

    private static void SignalRunningInstance()
    {
        try
        {
            using var signal = EventWaitHandle.OpenExisting(ShowSignalName);
            signal.Set();
        }
        catch
        {
            // The other instance is still starting or just exiting; nothing else to do.
        }
    }

    private string Text(string key) => (string)FindResource(key);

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
