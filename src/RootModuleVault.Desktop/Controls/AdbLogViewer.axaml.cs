using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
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
        DisableLiveLogUndo();
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        IsVisibleProperty.Changed.AddClassHandler<AdbLogViewer>((viewer, _) => viewer.OnIsVisibleChanged());
        AutoScrollBox.IsCheckedChanged += OnAutoScrollChanged;
        LogEditor.TextArea.TextView.ScrollOffsetChanged += OnScrollOffsetChanged;
    }

    private void DisableLiveLogUndo()
    {
        if (LogEditor?.Document is null)
            return;

        LogEditor.Document.UndoStack.SizeLimit = 0;
        LogEditor.Document.UndoStack.ClearAll();
    }

    private void ClearLiveLogUndo()
    {
        LogEditor.Document.UndoStack.ClearAll();
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        DisableLiveLogUndo();
        SyncDocumentFromSession(forceRebuild: true);
    }

    private void OnIsVisibleChanged()
    {
        if (!IsVisible || !_documentDirty)
            return;
        SyncDocumentFromSession(forceRebuild: true);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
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

        AutoScrollBox.IsChecked = _session.AutoScrollLiveLog;
        if (_session.AutoScrollLiveLog)
        {
            _userAtBottom = true;
            SyncDocumentFromSession(forceRebuild: true);
            MaybeScrollToEnd();
        }
    }

    private void OnAutoScrollChanged(object? sender, RoutedEventArgs e)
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

    private void OnScrollOffsetChanged(object? sender, EventArgs e)
    {
        if (_ignoreScrollEvents)
            return;

        var textView = LogEditor.TextArea.TextView;
        if (textView.Bounds.Height <= 0 || textView.DocumentHeight <= 0)
            return;

        _userAtBottom = IsViewportAtBottom();
        if (_session is not null)
            _session.AutoScrollLiveLog = _userAtBottom;
    }

    private bool IsViewportAtBottom()
    {
        var textView = LogEditor.TextArea.TextView;
        var extent = textView.DocumentHeight;
        var viewport = textView.Bounds.Height;
        if (extent <= viewport + 1)
            return true;

        var maxOffset = Math.Max(0, extent - viewport);
        return textView.ScrollOffset.Y >= maxOffset - 8;
    }

    private void OnLiveLinesChanged(object? sender, EventArgs e)
        => Dispatcher.UIThread.Post(() => SyncDocumentFromSession(forceRebuild: false));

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
        if (_session is null || LogEditor.Document is null)
            return;

        var lines = _session.LiveLines;
        var take = Math.Min(lines.Count, LiveLogUiBatching.MaxViewerLines);
        var start = lines.Count - take;

        using (LogEditor.Document.RunUpdate())
        {
            LogEditor.Document.Text = "";
            for (var i = 0; i < take; i++)
            {
                if (i > 0)
                    LogEditor.Document.Insert(LogEditor.Document.TextLength, Environment.NewLine);
                LogEditor.Document.Insert(LogEditor.Document.TextLength, lines[start + i]);
            }
        }

        ClearLiveLogUndo();
        _syncedLiveCount = lines.Count;
        _syncedFirstLine = lines.Count > 0 ? lines[0] : null;
        MaybeScrollToEnd();
    }

    private void AppendFrom(int index)
    {
        if (_session is null || LogEditor.Document is null)
            return;

        using (LogEditor.Document.RunUpdate())
        {
            for (var i = index; i < _session.LiveLines.Count; i++)
            {
                if (LogEditor.Document.TextLength > 0)
                    LogEditor.Document.Insert(LogEditor.Document.TextLength, Environment.NewLine);
                LogEditor.Document.Insert(LogEditor.Document.TextLength, _session.LiveLines[i]);
            }
        }

        ClearLiveLogUndo();
        TrimDocumentToViewerCap();
        _syncedLiveCount = _session.LiveLines.Count;
        _syncedFirstLine = _session.LiveLines.Count > 0 ? _session.LiveLines[0] : null;
        MaybeScrollToEnd();
    }

    private void TrimDocumentToViewerCap()
    {
        if (LogEditor.Document is null)
            return;

        var max = LiveLogUiBatching.MaxViewerLines;
        while (LogEditor.Document.LineCount > max)
        {
            var first = LogEditor.Document.GetLineByNumber(1);
            var removeLen = first.TotalLength;
            if (removeLen <= 0)
                break;
            LogEditor.Document.Remove(0, removeLen);
        }

        ClearLiveLogUndo();
    }

    private void ClearDocument()
    {
        if (LogEditor.Document is null)
            return;
        LogEditor.Document.Text = "";
        ClearLiveLogUndo();
        _syncedLiveCount = 0;
        _syncedFirstLine = null;
    }

    private void MaybeScrollToEnd()
    {
        if (_session?.AutoScrollLiveLog != true && !_userAtBottom)
            return;

        _ignoreScrollEvents = true;
        try
        {
            LogEditor.CaretOffset = LogEditor.Document.TextLength;
            LogEditor.ScrollToEnd();
        }
        finally
        {
            _ignoreScrollEvents = false;
            _userAtBottom = true;
        }
    }

    private async void OnCopyAllClick(object? sender, RoutedEventArgs e)
    {
        var text = LogEditor.Document?.Text ?? "";
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
            await clipboard.SetTextAsync(text);
    }

    private async void OnCopySelectionClick(object? sender, RoutedEventArgs e)
    {
        var text = LogEditor.SelectedText;
        if (string.IsNullOrEmpty(text))
            text = LogEditor.Document?.Text ?? "";
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
            await clipboard.SetTextAsync(text);
    }

    private void OnSelectAllClick(object? sender, RoutedEventArgs e)
        => LogEditor.SelectAll();
}
