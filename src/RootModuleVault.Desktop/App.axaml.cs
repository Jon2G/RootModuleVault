using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using RootModuleVault.Desktop.Services;
using RootModuleVault.Desktop.ViewModels;
using RootModuleVault.Desktop.Views;

namespace RootModuleVault.Desktop;

public partial class App : Application
{
    private MainViewModel? _mainViewModel;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var dialogs = new UiDialogService(() => desktop.MainWindow);
            _mainViewModel = new MainViewModel(dialogs);
            desktop.MainWindow = new MainWindow
            {
                DataContext = _mainViewModel
            };
            desktop.Exit += (_, _) => _mainViewModel?.AdbLog.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
