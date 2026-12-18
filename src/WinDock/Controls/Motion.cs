using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace WinDock.Controls;

/// <summary>
/// Entrance motion shared by every surface that appears (flyouts, panels, windows):
/// <c>controls:Motion.Enter="Up"</c> fades the element in and slides it a few pixels each time it becomes visible.
/// Values: <c>Up</c> (comes from below, for things that open above the dock), <c>Down</c> (from above), <c>Fade</c> (no
/// slide). Durations, distance and easing come from the motion tokens (MotionMedium, MotionSlideDistance, EaseOutCubic).
/// Skipped while a fullscreen app is in front (game mode), where nothing should animate.
/// </summary>
public static class Motion
{
    public static readonly DependencyProperty EnterProperty = DependencyProperty.RegisterAttached(
        "Enter", typeof(string), typeof(Motion), new PropertyMetadata(null, OnEnterChanged));

    public static string? GetEnter(DependencyObject d) => (string?)d.GetValue(EnterProperty);
    public static void SetEnter(DependencyObject d, string? value) => d.SetValue(EnterProperty, value);

    /// <summary>Set by the app when a fullscreen app is in front: entrances are instant then.</summary>
    public static bool Suspended { get; set; }

    private static void OnEnterChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        fe.IsVisibleChanged -= OnIsVisibleChanged;
        if (e.NewValue is string { Length: > 0 }) fe.IsVisibleChanged += OnIsVisibleChanged;
    }

    private static void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is FrameworkElement fe && e.NewValue is true) Play(fe);
    }

    /// <summary>Plays the entrance now (also usable from code for content that changes without a visibility change).</summary>
    public static void Play(FrameworkElement fe)
    {
        if (Suspended) return;
        string mode = GetEnter(fe) ?? "Up";
        var duration = Find(fe, "MotionMedium", new Duration(TimeSpan.FromMilliseconds(220)));
        var ease = Find<IEasingFunction>(fe, "EaseOutCubic", new CubicEase { EasingMode = EasingMode.EaseOut });
        double distance = Find(fe, "MotionSlideDistance", 8.0);

        fe.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        if (mode == "Fade") return;

        if (fe.RenderTransform is not TranslateTransform shift || shift.IsFrozen)
        {
            shift = new TranslateTransform();
            fe.RenderTransform = shift;
        }
        double from = mode == "Down" ? -distance : distance;
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, 0, duration) { EasingFunction = ease });
    }

    private static T Find<T>(FrameworkElement fe, string key, T fallback) =>
        fe.TryFindResource(key) is T value ? value : fallback;
}
