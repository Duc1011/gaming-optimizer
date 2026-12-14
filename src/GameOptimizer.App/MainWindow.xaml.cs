using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using GameOptimizer.UI.ViewModels;

namespace GameOptimizer.UI;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _scrollPending;
    private bool _exitRequested;
    private bool _disposed;
    private Task? _initialization;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel(Dispatcher);
        DataContext = _viewModel;

        // Group tweaks by category with FPS-impact categories first and Network/Ping clearly separated at the bottom.
        var view = CollectionViewSource.GetDefaultView(_viewModel.Tweaks);
        view.SortDescriptions.Add(new SortDescription(nameof(TweakItemViewModel.CategorySortOrder), ListSortDirection.Ascending));
        view.SortDescriptions.Add(new SortDescription(nameof(TweakItemViewModel.OriginalIndex), ListSortDirection.Ascending));
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(TweakItemViewModel.CategoryName)));

        // Keep the live log scrolled to the newest line.
        _viewModel.Logs.CollectionChanged += OnLogsChanged;
    }

    public MainViewModel ViewModel => _viewModel;

    /// <summary>Raised when X hid the window to the tray (the app keeps running).</summary>
    public event EventHandler? HiddenToTray;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _viewModel.SetWindowVisible(true);
        await EnsureInitializedAsync();
    }

    /// <summary>Hardware detection etc. runs once, whether the window opens normally or starts hidden (--tray).</summary>
    public Task EnsureInitializedAsync() => _initialization ??= _viewModel.InitializeAsync();

    /// <summary>Start-up from "Khởi động cùng Windows": initialize (auto Gaming Boost) without showing the window.</summary>
    public void StartHidden()
    {
        _viewModel.SetWindowVisible(false);
        _ = EnsureInitializedAsync();
    }

    public void ShowFromTray()
    {
        if (!IsVisible)
        {
            Show();
        }

        _viewModel.SetWindowVisible(true);

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        // Bring to front even when another app has focus.
        Topmost = true;
        Topmost = false;
        Focus();
    }

    /// <summary>"Thoát hẳn": really close (stops Gaming Boost, saves state).</summary>
    public bool TryExitApp()
    {
        if (_viewModel.IsBusy)
        {
            return false;
        }

        _exitRequested = true;
        Close();
        // If launched hidden (--tray) and never shown, WPF Close() skips OnClosing — guarantee cleanup now.
        DisposeViewModelOnce();
        return true;
    }

    /// <summary>Windows is logging off / shutting down: never cancel the close, save and release now.</summary>
    public void PrepareForSessionEnd()
    {
        _exitRequested = true;
        DisposeViewModelOnce();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_exitRequested && _viewModel.CloseToTray)
        {
            e.Cancel = true;
            _viewModel.SetWindowVisible(false);
            Hide();
            HiddenToTray?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (!_exitRequested && _viewModel.IsBusy)
        {
            e.Cancel = true;
            return;
        }

        // Restores Gaming Boost process settings before exit.
        DisposeViewModelOnce();
    }

    private void DisposeViewModelOnce()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _viewModel.Dispose();
    }

    private void OnLogsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Never touch the ListBox inside CollectionChanged: the ItemsControl may not have processed
        // the change yet ("ItemsControl is inconsistent with its items source"). Defer, and coalesce
        // bursts of log lines into a single scroll.
        if (e.Action != NotifyCollectionChangedAction.Add || _scrollPending)
        {
            return;
        }

        _scrollPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _scrollPending = false;
            var count = LogList.Items.Count;
            if (count > 0)
            {
                LogList.ScrollIntoView(LogList.Items[count - 1]);
            }
        }));
    }
}
