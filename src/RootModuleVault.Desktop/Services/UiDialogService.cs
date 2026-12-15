using System.Windows;
using System.Windows.Controls;

namespace RootModuleVault.Desktop.Services;

public interface IDialogService
{
    Task<bool> ConfirmAsync(string title, string message);
    Task AlertAsync(string title, string message);
}

public sealed class UiDialogService : IDialogService
{
    public Task<bool> ConfirmAsync(string title, string message)
        => RunOnUiThreadAsync(() => ShowConfirmDialog(title, message));

    public async Task AlertAsync(string title, string message)
        => await RunOnUiThreadAsync(() =>
        {
            ShowAlertDialog(title, message);
            return true;
        });

    private static Task<T> RunOnUiThreadAsync<T>(Func<T> action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
            return Task.FromResult(action());

        return dispatcher.InvokeAsync(action).Task;
    }

    private static bool ShowConfirmDialog(string title, string message)
    {
        var dialog = CreateDialogWindow(title);
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 16)
        });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        var yes = new Button
        {
            Content = "Yes",
            Width = 80,
            IsDefault = true,
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "Confirm and continue with this action"
        };
        var no = new Button
        {
            Content = "No",
            Width = 80,
            IsCancel = true,
            ToolTip = "Cancel and close this dialog without making changes"
        };

        yes.Click += (_, _) => dialog.DialogResult = true;
        no.Click += (_, _) => dialog.DialogResult = false;

        buttons.Children.Add(yes);
        buttons.Children.Add(no);
        panel.Children.Add(buttons);
        dialog.Content = panel;

        return dialog.ShowDialog() == true;
    }

    private static void ShowAlertDialog(string title, string message)
    {
        var dialog = CreateDialogWindow(title);
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 16)
        });

        var ok = new Button
        {
            Content = "OK",
            Width = 80,
            IsDefault = true,
            IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right,
            ToolTip = "Acknowledge and close this dialog"
        };
        ok.Click += (_, _) => dialog.DialogResult = true;

        panel.Children.Add(ok);
        dialog.Content = panel;

        dialog.ShowDialog();
    }

    private static Window CreateDialogWindow(string title)
    {
        var owner = Application.Current?.MainWindow;
        var hasLoadedOwner = owner is { IsLoaded: true };
        var dialog = new Window
        {
            Title = title,
            Width = 480,
            MinHeight = 150,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            WindowStartupLocation = hasLoadedOwner
                ? WindowStartupLocation.CenterOwner
                : WindowStartupLocation.CenterScreen
        };

        if (hasLoadedOwner)
            dialog.Owner = owner;

        return dialog;
    }
}
