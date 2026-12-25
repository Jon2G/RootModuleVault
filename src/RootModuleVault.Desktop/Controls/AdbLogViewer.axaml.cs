using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RootModuleVault.Core.Adb;
using RootModuleVault.Core.Logging;

namespace RootModuleVault.Desktop.Controls;

public partial class AdbLogViewer : UserControl
{
    private readonly List<Visual> _watchedAncestors = [];
    private AdbCommandLog? _session;
    private ScrollViewer? _scrollViewer;
    private bool _sessionAttached;
    private bool _userAtBottom = true;
    private bool _ignoreScrollEvents;
    private bool _documentDirty;
    private bool _suppressAutoScrollEvent;

    public AdbLogViewer()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
        AutoScrollBox.IsCheckedChanged += OnAutoScrollChanged;
        LogTextBox.AddHandler(ScrollViewer.ScrollChangedEvent, OnLogScrollChanged);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == Visual.IsVisibleProperty)
            HandleVisibilityChanged();
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        _scrollViewer = LogTextBox.FindDescendantOfType<ScrollViewer>();
        SyncDocumentFromSession();
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        AttachAncestorWatchers();
        if (DataContext is AdbCommandLog session)
        {
            AttachSession(session);
            if (_documentDirty)
                SyncDocumentFromSession();
        }
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        DetachAncestorWatchers();
        DetachSessionEvents();
        _scrollViewer = null;
        _documentDirty = true;
    }

    private void AttachAncestorWatchers()
    {
        DetachAncestorWatchers();
        foreach (var ancestor in this.GetVisualAncestors())
        {
            ancestor.PropertyChanged += OnAncestorPropertyChanged;
            _watchedAncestors.Add(ancestor);
        }
    }

    private void DetachAncestorWatchers()
    {
        foreach (var ancestor in _watchedAncestors)
            ancestor.PropertyChanged -= OnAncestorPropertyChanged;
        _watchedAncestors.Clear();
    }

    private void OnAncestorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.IsVisibleProperty)
            HandleVisibilityChanged();
    }

    private bool IsEffectivelyVisibleNow()
    {
        if (!IsVisible || _watchedAncestors.Count == 0)
            return IsVisible && IsEffectivelyVisible;

        foreach (var ancestor in _watchedAncestors)
        {
            if (!ancestor.IsVisible)
                return false;
        }

        return true;
    }

    private void HandleVisibilityChanged()
    {
        if (!IsEffectivelyVisibleNow() || !_documentDirty)
            return;

        SyncDocumentFromSession();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        DetachSession();
        if (DataContext is AdbCommandLog session)
        {
            AttachSession(session);
            SetAutoScrollCheckBox(session.AutoScrollLiveLog);
            SyncDocumentFromSession();
        }
        else
        {
            ClearDocument();
        }
    }

    private void AttachSession(AdbCommandLog session)
    {
        if (_sessionAttached && ReferenceEquals(_session, session))
            return;

        DetachSessionEvents();
        _session = session;
        _session.LiveLinesChanged += OnLiveLinesChanged;
        _session.PropertyChanged += OnSessionPropertyChanged;
        _sessionAttached = true;
    }

    private void DetachSessionEvents()
    {
        if (!_sessionAttached || _session is null)
            return;

        _session.LiveLinesChanged -= OnLiveLinesChanged;
        _session.PropertyChanged -= OnSessionPropertyChanged;
        _sessionAttached = false;
    }

    private void DetachSession()
    {
        DetachSessionEvents();
        _session = null;
    }

    private void SetAutoScrollCheckBox(bool value)
    {
        _suppressAutoScrollEvent = true;
        try
        {
            AutoScrollBox.IsChecked = value;
        }
        finally
        {
            _suppressAutoScrollEvent = false;
        }
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AdbCommandLog.AutoScrollLiveLog) || _session is null)
            return;

        if (AutoScrollBox.IsChecked != _session.AutoScrollLiveLog)
            SetAutoScrollCheckBox(_session.AutoScrollLiveLog);

        if (_session.AutoScrollLiveLog)
        {
            _userAtBottom = true;
            SyncDocumentFromSession();
            MaybeScrollToEnd();
        }
        else
        {
            _userAtBottom = false;
        }
    }

    private void OnAutoScrollChanged(object? sender, RoutedEventArgs e)
    {
        if (_suppressAutoScrollEvent || _session is null)
            return;

        var isChecked = AutoScrollBox.IsChecked == true;
        _session.AutoScrollLiveLog = isChecked;
        if (isChecked)
        {
            _userAtBottom = true;
            MaybeScrollToEnd();
        }
        else
        {
            _userAtBottom = false;
        }
    }

    private void OnLogScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        var sv = e.Source as ScrollViewer;
        if (sv is not null)
            _scrollViewer = sv;

        if (sv is null || sv.Viewport.Height <= 0 || sv.Extent.Height <= 0)
            return;

        // Handle extent/viewport growth before _ignoreScrollEvents so text updates still scroll to end.
        if (e.ExtentDelta.Y != 0 || e.ViewportDelta.Y != 0)
        {
            if (_session?.AutoScrollLiveLog == true)
                ScrollToEndGuarded(sv);
            return;
        }

        if (_ignoreScrollEvents || e.OffsetDelta.Y == 0)
            return;

        _userAtBottom = IsViewportAtBottom(sv.Offset.Y, sv.Viewport.Height, sv.Extent.Height);
        if (_session is not null)
            _session.AutoScrollLiveLog = _userAtBottom;
    }

    private static bool IsViewportAtBottom(double verticalOffset, double viewportHeight, double extentHeight)
    {
        if (extentHeight <= viewportHeight + 1)
            return true;

        var maxOffset = Math.Max(0, extentHeight - viewportHeight);
        return verticalOffset >= maxOffset - 8;
    }

    private void OnLiveLinesChanged(object? sender, EventArgs e)
        => Dispatcher.UIThread.Post(SyncDocumentFromSession);

    private void SyncDocumentFromSession()
    {
        if (_session is null)
            return;

        if (!IsEffectivelyVisibleNow())
        {
            _documentDirty = true;
            return;
        }

        _documentDirty = false;
        RebuildDocument();
    }

    private void RebuildDocument()
    {
        if (_session is null)
            return;

        var lines = _session.LiveLines;
        var take = Math.Min(lines.Count, LiveLogUiBatching.MaxViewerLines);
        var start = lines.Count - take;
        var newText = take > 0
            ? string.Join(Environment.NewLine, lines.Skip(start).Take(take))
            : string.Empty;

        var shouldAutoScroll = _session.AutoScrollLiveLog;
        var sv = GetScrollViewer();
        var savedOffset = !shouldAutoScroll && sv is not null ? sv.Offset : (Vector?)null;

        _ignoreScrollEvents = true;
        try
        {
            LogTextBox.Text = newText;
        }
        finally
        {
            _ignoreScrollEvents = false;
        }

        if (shouldAutoScroll)
        {
            MaybeScrollToEnd();
        }
        else if (savedOffset is Vector offset)
        {
            Dispatcher.UIThread.Post(() => RestoreScrollOffset(offset), DispatcherPriority.Background);
        }
    }

    private void RestoreScrollOffset(Vector savedOffset)
    {
        if (_session?.AutoScrollLiveLog == true)
            return;

        var sv = GetScrollViewer();
        if (sv is null)
            return;

        var maxX = Math.Max(0, sv.Extent.Width - sv.Viewport.Width);
        var maxY = Math.Max(0, sv.Extent.Height - sv.Viewport.Height);
        var clamped = new Vector(
            Math.Clamp(savedOffset.X, 0, maxX),
            Math.Clamp(savedOffset.Y, 0, maxY));

        _ignoreScrollEvents = true;
        try
        {
            sv.Offset = clamped;
        }
        finally
        {
            _ignoreScrollEvents = false;
        }
    }

    private void ClearDocument()
    {
        _ignoreScrollEvents = true;
        try
        {
            LogTextBox.Clear();
        }
        finally
        {
            _ignoreScrollEvents = false;
        }
    }

    private ScrollViewer? GetScrollViewer()
        => _scrollViewer ??= LogTextBox.FindDescendantOfType<ScrollViewer>();

    private void MaybeScrollToEnd()
    {
        if (_session?.AutoScrollLiveLog != true)
            return;

        ScrollToEndGuarded(GetScrollViewer());
    }

    private void ScrollToEndGuarded(ScrollViewer? sv)
    {
        if (sv is null)
            return;

        _ignoreScrollEvents = true;
        try
        {
            sv.ScrollToEnd();
        }
        finally
        {
            _ignoreScrollEvents = false;
            _userAtBottom = true;
        }
    }

    private async void OnCopyAllClick(object? sender, RoutedEventArgs e)
        => await TrySetClipboardTextAsync(LogTextBox.Text ?? string.Empty);

    private async void OnCopySelectionClick(object? sender, RoutedEventArgs e)
    {
        var text = LogTextBox.SelectedText;
        if (string.IsNullOrEmpty(text))
            text = LogTextBox.Text ?? string.Empty;
        await TrySetClipboardTextAsync(text);
    }

    private void OnSelectAllClick(object? sender, RoutedEventArgs e)
    {
        LogTextBox.Focus();
        LogTextBox.SelectAll();
    }

    private async Task TrySetClipboardTextAsync(string text)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
            return;

        try
        {
            await clipboard.SetTextAsync(text);
        }
        catch
        {
            // Clipboard can fail transiently under Wayland, X11, or headless sessions.
        }
    }
}
