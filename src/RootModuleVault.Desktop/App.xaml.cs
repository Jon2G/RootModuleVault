using System.Windows;
using RootModuleVault.Desktop.ViewModels;
using RootModuleVault.Desktop.Views;

namespace RootModuleVault.Desktop;

public partial class App : Application
{
    private MainViewModel? _mainViewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mainViewModel = new MainViewModel();
        var window = new MainWindow
        {
            DataContext = _mainViewModel
        };
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainViewModel?.AdbLog.Dispose();
        base.OnExit(e);
    }
}
