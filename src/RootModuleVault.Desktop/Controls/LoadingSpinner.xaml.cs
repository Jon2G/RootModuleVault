using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace RootModuleVault.Desktop.Controls;

public partial class LoadingSpinner : UserControl
{
    private static readonly Duration SpinDuration = new(TimeSpan.FromMilliseconds(850));

    public LoadingSpinner()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateAnimation();
        Unloaded += (_, _) => StopAnimation();
        IsVisibleChanged += (_, _) => UpdateAnimation();
    }

    private void UpdateAnimation()
    {
        if (IsLoaded && IsVisible)
            StartAnimation();
        else
            StopAnimation();
    }

    private void StartAnimation()
    {
        var anim = new DoubleAnimation(0, 360, SpinDuration)
        {
            RepeatBehavior = RepeatBehavior.Forever
        };
        SpinnerRotate.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, anim);
    }

    private void StopAnimation()
    {
        SpinnerRotate.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, null);
    }
}
