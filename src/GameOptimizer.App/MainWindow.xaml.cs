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

    private async void OnLoaded(object sender, RoutedEventArgs e) => await _viewModel.InitializeAsync();

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        // Releases Gaming Boost (timer resolution) before exit.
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
