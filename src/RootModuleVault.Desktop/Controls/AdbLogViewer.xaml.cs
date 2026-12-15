using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using RootModuleVault.Core.Adb;
using RootModuleVault.Core.Logging;

namespace RootModuleVault.Desktop.Controls;

public partial class AdbLogViewer : UserControl
{
    private AdbCommandLog? _session;
    private int _syncedLiveCount;
    private string? _syncedFirstLine;
    private bool _userAtBottom = true;
    private bool _ignoreScrollEvents;
    private bool _documentDirty;

    public AdbLogViewer()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        IsVisibleChanged += OnIsVisibleChanged;
        AutoScrollBox.Checked += OnAutoScrollChanged;
        AutoScrollBox.Unchecked += OnAutoScrollChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SyncDocumentFromSession(forceRebuild: true);
    }

    private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible || !_documentDirty)
            return;

        SyncDocumentFromSession(forceRebuild: true);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        DetachSession();
        if (DataContext is AdbCommandLog session)
        {
            _session = session;
            _session.LiveLinesChanged += OnLiveLinesChanged;
            _session.PropertyChanged += OnSessionPropertyChanged;
            AutoScrollBox.IsChecked = _session.AutoScrollLiveLog;
            SyncDocumentFromSession(forceRebuild: true);
        }
        else
        {
            ClearDocument();
        }
    }

    private void DetachSession()
    {
        if (_session is null)
            return;

        _session.LiveLinesChanged -= OnLiveLinesChanged;
        _session.PropertyChanged -= OnSessionPropertyChanged;
        _session = null;
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AdbCommandLog.AutoScrollLiveLog) || _session is null)
            return;

        if (AutoScrollBox.IsChecked != _session.AutoScrollLiveLog)
            AutoScrollBox.IsChecked = _session.AutoScrollLiveLog;

        if (_session.AutoScrollLiveLog)
        {
            _userAtBottom = true;
            SyncDocumentFromSession(forceRebuild: true);
            MaybeScrollToEnd();
        }
    }

    private void OnAutoScrollChanged(object sender, RoutedEventArgs e)
    {
        if (_session is null)
            return;

        _session.AutoScrollLiveLog = AutoScrollBox.IsChecked == true;
        if (_session.AutoScrollLiveLog)
        {
            _userAtBottom = true;
            MaybeScrollToEnd();
        }
    }

    private void OnLogScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (_ignoreScrollEvents)
            return;

        if (e.ViewportHeight <= 0 || e.ExtentHeight <= 0)
            return;

        if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0)
        {
            if (_session?.AutoScrollLiveLog == true || _userAtBottom)
                ScrollToEndGuarded();
            return;
        }

        if (e.VerticalChange == 0)
            return;

        _userAtBottom = IsViewportAtBottom(e.VerticalOffset, e.ViewportHeight, e.ExtentHeight);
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
        => Dispatcher.BeginInvoke(() => SyncDocumentFromSession(forceRebuild: false));

    private void SyncDocumentFromSession(bool forceRebuild)
    {
        if (_session is null)
            return;

        if (!IsVisible)
        {
            _documentDirty = true;
            return;
        }

        _documentDirty = false;

        if (forceRebuild || _session.LiveLines.Count == 0)
        {
            RebuildDocument();
            return;
        }

        var first = _session.LiveLines.Count > 0 ? _session.LiveLines[0] : null;
        var headChanged = _session.LiveLines.Count < _syncedLiveCount
                          || !string.Equals(_syncedFirstLine, first, StringComparison.Ordinal);

        if (headChanged)
        {
            RebuildDocument();
            return;
        }

        if (_session.LiveLines.Count > _syncedLiveCount)
            AppendFrom(_syncedLiveCount);

        MaybeScrollToEnd();
    }

    private void RebuildDocument()
    {
        if (_session is null)
            return;

        var lines = _session.LiveLines;
        var take = Math.Min(lines.Count, LiveLogUiBatching.MaxViewerLines);
        var start = lines.Count - take;

        _ignoreScrollEvents = true;
        try
        {
            LogTextBox.Text = take > 0
                ? string.Join(Environment.NewLine, lines.Skip(start).Take(take))
                : "";
        }
        finally
        {
            _ignoreScrollEvents = false;
        }

        _syncedLiveCount = lines.Count;
        _syncedFirstLine = lines.Count > 0 ? lines[0] : null;
        MaybeScrollToEnd();
    }

    private void AppendFrom(int index)
    {
        if (_session is null)
            return;

        var sb = new StringBuilder();
        var hasExisting = LogTextBox.Text.Length > 0;
        for (var i = index; i < _session.LiveLines.Count; i++)
        {
            if (hasExisting || sb.Length > 0)
                sb.AppendLine();
            sb.Append(_session.LiveLines[i]);
        }

        _ignoreScrollEvents = true;
        try
        {
            LogTextBox.AppendText(sb.ToString());
        }
        finally
        {
            _ignoreScrollEvents = false;
        }

        if (LogTextBox.LineCount > LiveLogUiBatching.MaxViewerLines)
        {
            RebuildDocument();
            return;
        }

        _syncedLiveCount = _session.LiveLines.Count;
        _syncedFirstLine = _session.LiveLines.Count > 0 ? _session.LiveLines[0] : null;
        MaybeScrollToEnd();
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

        _syncedLiveCount = 0;
        _syncedFirstLine = null;
    }

    private void MaybeScrollToEnd()
    {
        if (_session?.AutoScrollLiveLog != true && !_userAtBottom)
            return;

        ScrollToEndGuarded();
    }

    private void ScrollToEndGuarded()
    {
        _ignoreScrollEvents = true;
        try
        {
            LogTextBox.CaretIndex = LogTextBox.Text.Length;
            LogTextBox.ScrollToEnd();
        }
        finally
        {
            _ignoreScrollEvents = false;
            _userAtBottom = true;
        }
    }

    private void OnCopyAllClick(object sender, RoutedEventArgs e)
        => TrySetClipboardText(LogTextBox.Text);

    private void OnCopySelectionClick(object sender, RoutedEventArgs e)
    {
        var text = LogTextBox.SelectedText;
        if (string.IsNullOrEmpty(text))
            text = LogTextBox.Text;
        TrySetClipboardText(text);
    }

    private void OnSelectAllClick(object sender, RoutedEventArgs e)
    {
        LogTextBox.Focus();
        LogTextBox.SelectAll();
    }

    private static void TrySetClipboardText(string text)
    {
        try
        {
            Clipboard.SetText(text ?? "");
        }
        catch (ExternalException)
        {
            // Clipboard can be transiently locked by another Windows process.
        }
    }
}
