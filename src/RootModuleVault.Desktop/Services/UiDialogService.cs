using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace RootModuleVault.Desktop.Services;

public interface IDialogService
{
    Task<bool> ConfirmAsync(string title, string message);
    Task AlertAsync(string title, string message);
}

public sealed class UiDialogService : IDialogService
{
    public async Task<bool> ConfirmAsync(string title, string message)
    {
        var window = GetMainWindow();
        if (window is null)
            return false;

        var dialog = new Window
        {
            Title = title,
            Width = 480,
            Height = 220,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = BuildConfirmContent(message, out var tcs)
        };
        await dialog.ShowDialog(window);
        return await tcs.Task;
    }

    public async Task AlertAsync(string title, string message)
    {
        var window = GetMainWindow();
        if (window is null)
            return;

        var dialog = new Window
        {
            Title = title,
            Width = 480,
            Height = 220,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = BuildAlertContent(message, out var tcs)
        };
        await dialog.ShowDialog(window);
        await tcs.Task;
    }

    private static Window? GetMainWindow()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            return desktop.MainWindow;
        return null;
    }

    private static Control BuildConfirmContent(string message, out TaskCompletionSource<bool> tcs)
    {
        tcs = new TaskCompletionSource<bool>();
        var local = tcs;
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        var buttons = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        var yes = new Button { Content = "Yes", Width = 80 };
        var no = new Button { Content = "No", Width = 80 };
        yes.Click += (_, _) => { local.TrySetResult(true); CloseParent(yes); };
        no.Click += (_, _) => { local.TrySetResult(false); CloseParent(no); };
        buttons.Children.Add(yes);
        buttons.Children.Add(no);
        panel.Children.Add(buttons);
        return panel;
    }

    private static Control BuildAlertContent(string message, out TaskCompletionSource<bool> tcs)
    {
        tcs = new TaskCompletionSource<bool>();
        var local = tcs;
        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        var ok = new Button { Content = "OK", Width = 80, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        ok.Click += (_, _) => { local.TrySetResult(true); CloseParent(ok); };
        panel.Children.Add(ok);
        return panel;
    }

    private static void CloseParent(Control control)
    {
        var window = TopLevel.GetTopLevel(control) as Window;
        window?.Close();
    }
}
