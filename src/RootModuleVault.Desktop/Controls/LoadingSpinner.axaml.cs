using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace RootModuleVault.Desktop.Controls;

public partial class LoadingSpinner : UserControl
{
    private readonly List<Visual> _watchedAncestors = [];

    public LoadingSpinner()
    {
        InitializeComponent();
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == Visual.IsVisibleProperty)
            UpdateAnimation();
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        AttachAncestorWatchers();
        UpdateAnimation();
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        DetachAncestorWatchers();
        SpinnerCanvas.Classes.Set("spinning", false);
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
            UpdateAnimation();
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

    private void UpdateAnimation()
    {
        // Gate the infinite rotation on effective visibility so hidden or detached spinners stop ticking.
        SpinnerCanvas.Classes.Set("spinning", IsEffectivelyVisibleNow());
    }
}
