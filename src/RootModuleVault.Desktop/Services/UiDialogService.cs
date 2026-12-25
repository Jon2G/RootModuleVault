using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace RootModuleVault.Desktop.Services;

public interface IDialogService
{
    Task<bool> ConfirmAsync(string title, string message, bool isDestructive = false);
    Task AlertAsync(string title, string message);
    Task<string?> PickFileAsync(string title, string? initialDirectory = null);
}

public sealed class UiDialogService : IDialogService
{
    private static readonly IBrush DestructiveBg = new SolidColorBrush(Color.Parse("#C42B1C"));
    private static readonly IBrush DestructiveHoverBg = new SolidColorBrush(Color.Parse("#A82417"));
    private static readonly IBrush DestructivePressedBg = new SolidColorBrush(Color.Parse("#8F1D13"));

    private readonly Func<Window?> _ownerProvider;

    public UiDialogService()
        : this(GetApplicationMainWindow)
    {
    }

    public UiDialogService(Window owner)
        : this(() => owner)
    {
    }

    public UiDialogService(Func<Window?> ownerProvider)
    {
        _ownerProvider = ownerProvider ?? throw new ArgumentNullException(nameof(ownerProvider));
    }

    public Task<bool> ConfirmAsync(string title, string message, bool isDestructive = false)
        => RunOnUiThreadAsync(() => ShowConfirmDialogAsync(title, message, isDestructive));

    public async Task AlertAsync(string title, string message)
        => await RunOnUiThreadAsync(async () =>
        {
            await ShowAlertDialogAsync(title, message);
            return true;
        });

    public Task<string?> PickFileAsync(string title, string? initialDirectory = null)
        => RunOnUiThreadAsync(() => ShowOpenFilePickerAsync(title, initialDirectory));

    private static Task<T> RunOnUiThreadAsync<T>(Func<Task<T>> action)
    {
        if (Dispatcher.UIThread.CheckAccess())
            return action();

        return Dispatcher.UIThread.InvokeAsync(action);
    }

    private Window? GetOwner()
        => _ownerProvider() ?? GetApplicationMainWindow();

    private static Window? GetApplicationMainWindow()
        => Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop
            ? desktop.MainWindow
            : null;

    private async Task<string?> ShowOpenFilePickerAsync(string title, string? initialDirectory)
    {
        var owner = GetOwner();
        if (owner is null)
            return null;

        var topLevel = TopLevel.GetTopLevel(owner);
        if (topLevel?.StorageProvider is not { CanOpen: true } provider)
            return null;

        IStorageFolder? suggestedStart = null;
        if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
            suggestedStart = await provider.TryGetFolderFromPathAsync(initialDirectory);

        IReadOnlyList<FilePickerFileType>? fileTypeFilter = OperatingSystem.IsWindows()
            ?
            [
                new FilePickerFileType("adb executable") { Patterns = ["adb.exe", "*.exe"] },
                FilePickerFileTypes.All
            ]
            : null;

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = suggestedStart,
            FileTypeFilter = fileTypeFilter
        });

        var file = files.FirstOrDefault();
        return file?.TryGetLocalPath();
    }

    private async Task<bool> ShowConfirmDialogAsync(string title, string message, bool isDestructive)
    {
        var owner = GetOwner();
        var dialog = CreateDialogWindow(title, owner);

        var panel = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16
        };
        panel.Children.Add(CreateScrollableMessage(message));

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8
        };

        var confirmBtn = new Button
        {
            Content = isDestructive ? "Confirm" : "Yes",
            MinWidth = 88,
            IsDefault = true,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        if (isDestructive)
        {
            confirmBtn.Background = DestructiveBg;
            confirmBtn.Foreground = Brushes.White;
            confirmBtn.Resources["ButtonBackground"] = DestructiveBg;
            confirmBtn.Resources["ButtonBackgroundPointerOver"] = DestructiveHoverBg;
            confirmBtn.Resources["ButtonBackgroundPressed"] = DestructivePressedBg;
            confirmBtn.Resources["ButtonForeground"] = Brushes.White;
            confirmBtn.Resources["ButtonForegroundPointerOver"] = Brushes.White;
            confirmBtn.Resources["ButtonForegroundPressed"] = Brushes.White;
        }
        ToolTip.SetTip(confirmBtn, "Confirm and continue with this action");

        var cancelBtn = new Button
        {
            Content = isDestructive ? "Cancel" : "No",
            MinWidth = 88,
            IsCancel = true,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        ToolTip.SetTip(cancelBtn, "Cancel and close this dialog without making changes");

        // Record result before Close() so Closed cannot overwrite a confirm click with false.
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        confirmBtn.Click += (_, _) =>
        {
            tcs.TrySetResult(true);
            dialog.Close(true);
        };
        cancelBtn.Click += (_, _) =>
        {
            tcs.TrySetResult(false);
            dialog.Close(false);
        };
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                tcs.TrySetResult(false);
                dialog.Close(false);
            }
        };
        dialog.Closed += (_, _) => tcs.TrySetResult(false);

        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(confirmBtn);
        panel.Children.Add(buttons);
        dialog.Content = panel;

        if (owner is { IsVisible: true })
            return await dialog.ShowDialog<bool>(owner);

        dialog.Show();
        return await tcs.Task;
    }

    private async Task ShowAlertDialogAsync(string title, string message)
    {
        var owner = GetOwner();
        var dialog = CreateDialogWindow(title, owner);
        var panel = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16
        };
        panel.Children.Add(CreateScrollableMessage(message));

        var okBtn = new Button
        {
            Content = "OK",
            MinWidth = 88,
            IsDefault = true,
            IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        ToolTip.SetTip(okBtn, "Acknowledge and close this dialog");
        okBtn.Click += (_, _) => dialog.Close(true);
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                dialog.Close(true);
            }
        };

        panel.Children.Add(okBtn);
        dialog.Content = panel;

        if (owner is { IsVisible: true })
        {
            await dialog.ShowDialog<bool>(owner);
            return;
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        dialog.Closed += (_, _) => tcs.TrySetResult(true);
        dialog.Show();
        await tcs.Task;
    }

    private static ScrollViewer CreateScrollableMessage(string message)
        => new()
        {
            MaxHeight = 400,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 12, 0)
            }
        };

    private static Window CreateDialogWindow(string title, Window? owner)
    {
        var hasOwner = owner is { IsVisible: true };
        return new Window
        {
            Title = title,
            Width = 500,
            MinHeight = 150,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = hasOwner
                ? WindowStartupLocation.CenterOwner
                : WindowStartupLocation.CenterScreen
        };
    }
}
