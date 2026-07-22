using Avalonia.Controls.ApplicationLifetimes;
using CoreUtils.GitCore.UI.ViewModels;
using CoreUtils.GitCore.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace CoreUtils.GitCore.App;

/// <summary>Avalonia application composition root.</summary>
public partial class App : Avalonia.Application
{
    /// <summary>Gets the scoped application service provider after startup.</summary>
    public static IServiceProvider Services { get; set; } = null!;

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow
            {
                DataContext = Services.GetRequiredService<MainWindowViewModel>(),
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
