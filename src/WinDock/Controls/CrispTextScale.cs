using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WinDock.Controls;

/// <summary>
/// Keeps text crisp inside a container scaled by a fractional LayoutTransform (the dock strip, scaled by DockScale).
/// <para>
/// Set <c>CrispTextScale.Scale</c> on the scaled container (same value as its ScaleTransform). The value is inherited, and
/// every TextBlock below it gets FontSize × scale plus an inverse LayoutTransform (1 / scale). The net transform of the
/// text becomes identity: glyphs are laid out and rasterized at their real pixel size (Display mode + ClearType, as in
/// the settings window) instead of being drawn small and stretched by e.g. 1.354x. Layout size is unchanged.
/// </para>
/// <para>
/// The scale is only applied while the TextBlock is loaded: by then the XAML/template has set its authored FontSize, which
/// is captured as the base. On Unloaded the authored size is restored, so recycled templates start clean. Assumes FontSize
/// inside the strip is not changed by triggers or bindings while loaded (true for TaskbarWindow.xaml).
/// </para>
/// </summary>
public static class CrispTextScale
{
    public static readonly DependencyProperty ScaleProperty = DependencyProperty.RegisterAttached(
        "Scale",
        typeof(double),
        typeof(CrispTextScale),
        new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.Inherits, OnScaleChanged));

    private static readonly DependencyProperty BaseFontSizeProperty = DependencyProperty.RegisterAttached(
        "BaseFontSize", typeof(double), typeof(CrispTextScale), new PropertyMetadata(double.NaN));

    private static readonly DependencyProperty IsAppliedProperty = DependencyProperty.RegisterAttached(
        "IsApplied", typeof(bool), typeof(CrispTextScale), new PropertyMetadata(false));

    private static readonly DependencyProperty IsHookedProperty = DependencyProperty.RegisterAttached(
        "IsHooked", typeof(bool), typeof(CrispTextScale), new PropertyMetadata(false));

    public static double GetScale(DependencyObject obj) => (double)obj.GetValue(ScaleProperty);
    public static void SetScale(DependencyObject obj, double value) => obj.SetValue(ScaleProperty, value);

    private static void OnScaleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;

        if (!(bool)tb.GetValue(IsHookedProperty))
        {
            tb.SetValue(IsHookedProperty, true);
            tb.Loaded += OnLoaded;
            tb.Unloaded += OnUnloaded;
        }

        if (tb.IsLoaded)
        {
            Apply(tb);
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock tb) Apply(tb);
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is TextBlock tb) Restore(tb);
    }

    private static void Apply(TextBlock tb)
    {
        if (!(bool)tb.GetValue(IsAppliedProperty))
        {
            // Not scaled right now: FontSize is the authored value.
            tb.SetValue(BaseFontSizeProperty, tb.FontSize);
        }

        double scale = GetScale(tb);
        if (double.IsNaN(scale) || scale <= 0 || Math.Abs(scale - 1.0) < 0.001)
        {
            Restore(tb);
            return;
        }

        double baseSize = (double)tb.GetValue(BaseFontSizeProperty);
        tb.SetValue(IsAppliedProperty, true);
        tb.SetCurrentValue(TextBlock.FontSizeProperty, baseSize * scale);

        var inverse = new ScaleTransform(1.0 / scale, 1.0 / scale);
        inverse.Freeze();
        tb.LayoutTransform = inverse;
    }

    private static void Restore(TextBlock tb)
    {
        if (!(bool)tb.GetValue(IsAppliedProperty)) return;

        tb.SetValue(IsAppliedProperty, false);
        tb.SetCurrentValue(TextBlock.FontSizeProperty, (double)tb.GetValue(BaseFontSizeProperty));
        tb.ClearValue(FrameworkElement.LayoutTransformProperty);
    }
}
