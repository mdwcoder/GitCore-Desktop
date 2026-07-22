using Avalonia.Controls;
using Avalonia.Threading;
using CoreUtils.GitCore.UI.ViewModels;

namespace CoreUtils.GitCore.UI.Views;

/// <summary>Main GitCore Desktop window.</summary>
public partial class MainWindow : Window
{
    private readonly DispatcherTimer _memoryTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    /// <summary>Initializes the window.</summary>
    public MainWindow()
    {
        InitializeComponent();
        Opened += async (_, _) =>
        {
            if (DataContext is MainWindowViewModel viewModel)
            {
                await viewModel.InitializeAsync();
                await viewModel.ObserveMemoryAsync();
                _memoryTimer.Start();
            }
        };
        _memoryTimer.Tick += async (_, _) =>
        {
            if (DataContext is MainWindowViewModel viewModel) await viewModel.ObserveMemoryAsync();
        };
        Closed += (_, _) =>
        {
            _memoryTimer.Stop();
            (DataContext as IDisposable)?.Dispose();
        };
    }
}
