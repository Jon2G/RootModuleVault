using Avalonia.Controls;
using RootModuleVault.Desktop.ViewModels;

namespace RootModuleVault.Desktop.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    private void OnLibrariesDropDownOpened(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel vm)
            vm.RefreshLibraries();
    }
}
