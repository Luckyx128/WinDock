using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Size = System.Windows.Size;

namespace WinDock.Controls;

/// <summary>
/// The one icon element of WinDock: a Lucide line icon (see <see cref="LucideIcons"/>) drawn as a stroke.
/// <para>
/// <c>Kind</c> is the Lucide name ("settings", "cloud-rain"...), <c>Size</c> the box in DIPs and
/// <c>StrokeWidth</c> the line width in DIPs, constant at any size (default 1.5, like the Maestri UI).
/// The color is <c>Foreground</c>, inherited like text, so an icon inside a button follows the button's text color.
/// </para>
/// Never use font glyphs, emoji or characters as icons: use this control.
/// </summary>
public sealed class Icon : FrameworkElement
{
    private static readonly Dictionary<string, Geometry?> GeometryCache = new(StringComparer.OrdinalIgnoreCase);

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(Icon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(Icon),
        new FrameworkPropertyMetadata(16.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeWidthProperty = DependencyProperty.Register(
        nameof(StrokeWidth), typeof(double), typeof(Icon),
        new FrameworkPropertyMetadata(1.5, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(Icon),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    static Icon()
    {
        // Icons are decoration: let clicks reach the button/card under them.
        IsHitTestVisibleProperty.OverrideMetadata(typeof(Icon), new UIPropertyMetadata(false));
        SnapsToDevicePixelsProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(true));
    }

    public string? Kind
    {
        get => (string?)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public double StrokeWidth
    {
        get => (double)GetValue(StrokeWidthProperty);
        set => SetValue(StrokeWidthProperty, value);
    }

    public Brush? Foreground
    {
        get => (Brush?)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    protected override Size ArrangeOverride(Size finalSize) => finalSize;

    protected override void OnRender(DrawingContext dc)
    {
        Geometry? geometry = GetGeometry(Kind);
        double size = Size;
        if (geometry == null || size <= 0 || Foreground == null) return;

        // Centre the icon box inside the arranged area (e.g. when stretched by a parent).
        double ox = Math.Max(0, (RenderSize.Width - size) / 2);
        double oy = Math.Max(0, (RenderSize.Height - size) / 2);
        double scale = size / 24.0;

        var pen = new Pen(Foreground, StrokeWidth / scale)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        pen.Freeze();

        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, ox, oy));
        dc.DrawGeometry(null, pen, geometry);
        dc.Pop();
    }

    public static Geometry? GetGeometry(string? kind)
    {
        if (string.IsNullOrWhiteSpace(kind)) return null;
        if (GeometryCache.TryGetValue(kind, out var cached)) return cached;

        Geometry? geometry = null;
        if (LucideIcons.PathData.TryGetValue(kind, out string? data))
        {
            geometry = Geometry.Parse(data);
            geometry.Freeze();
        }
        else
        {
            System.Diagnostics.Debug.WriteLine($"[Icon] Unknown Lucide icon '{kind}'");
        }

        GeometryCache[kind] = geometry;
        return geometry;
    }
}
