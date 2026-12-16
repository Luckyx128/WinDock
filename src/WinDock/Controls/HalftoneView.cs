using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace WinDock.Controls;

/// <summary>
/// Animated halftone: the source (image, animated GIF, short video, or a built-in gradient) is sampled into a small
/// luminance grid and drawn as one dot per cell whose size follows the darkness. Values ease toward each new frame so
/// the dots "breathe"; a static source can get a soft ripple. Dots are rasterized into one WriteableBitmap per frame.
/// The clock runs at most ~30 fps and only while the control is visible, not paused by the host (fullscreen app) and
/// not covered by another window; a static source without ripple is drawn once and the clock stops.
/// </summary>
public sealed class HalftoneView : FrameworkElement
{
    public static readonly DependencyProperty SourceProperty = Reg(nameof(Source), typeof(string), null, reload: true);
    public static readonly DependencyProperty DotBrushProperty = Reg(nameof(DotBrush), typeof(Brush), Brushes.White);
    public static readonly DependencyProperty BackgroundBrushProperty = Reg(nameof(BackgroundBrush), typeof(Brush), Brushes.Black);
    public static readonly DependencyProperty CellSizeProperty = Reg(nameof(CellSize), typeof(double), 9.0, reload: true);
    public static readonly DependencyProperty RoundDotsProperty = Reg(nameof(RoundDots), typeof(bool), true);
    /// <summary>Draws each cell as a character from a density ramp instead of a dot.</summary>
    public static readonly DependencyProperty AsciiProperty = Reg(nameof(Ascii), typeof(bool), false, reload: true);
    public static readonly DependencyProperty InvertProperty = Reg(nameof(Invert), typeof(bool), false);
    public static readonly DependencyProperty SpeedProperty = Reg(nameof(Speed), typeof(double), 1.0, retime: true);
    public static readonly DependencyProperty RippleProperty = Reg(nameof(Ripple), typeof(bool), true, retime: true);
    public static readonly DependencyProperty IsPausedProperty = Reg(nameof(IsPaused), typeof(bool), false, retime: true);
    /// <summary>Dots pulse with the system audio (Windows' output peak meter); nothing is redrawn in silence.</summary>
    public static readonly DependencyProperty AudioReactiveProperty = Reg(nameof(AudioReactive), typeof(bool), false, retime: true);
    /// <summary>0..1, 0.5 = neutral; above adds an S-curve, below flattens.</summary>
    public static readonly DependencyProperty ContrastProperty = Reg(nameof(Contrast), typeof(double), 0.5, reload: true);
    /// <summary>0..1: unsharp mask plus Sobel edges, so face, hair and clothes keep their outline.</summary>
    public static readonly DependencyProperty DetailProperty = Reg(nameof(Detail), typeof(double), 0.5, reload: true);

    /// <summary>Custom dot color (#RRGGBB); null/invalid = theme accent (AccentColorBrush).</summary>
    public static readonly DependencyProperty DotColorProperty = DependencyProperty.Register(nameof(DotColor), typeof(string),
        typeof(HalftoneView), new PropertyMetadata(null, (d, _) => ((HalftoneView)d).ApplyColors()));
    /// <summary>Custom background color (#RRGGBB); null/invalid = theme surface (SurfaceBrush).</summary>
    public static readonly DependencyProperty BackgroundColorProperty = DependencyProperty.Register(nameof(BackgroundColor), typeof(string),
        typeof(HalftoneView), new PropertyMetadata(null, (d, _) => ((HalftoneView)d).ApplyColors()));
    public string? DotColor { get => (string?)GetValue(DotColorProperty); set => SetValue(DotColorProperty, value); }
    public string? BackgroundColor { get => (string?)GetValue(BackgroundColorProperty); set => SetValue(BackgroundColorProperty, value); }

    private void ApplyColors()
    {
        Apply(DotBrushProperty, DotColor, "AccentColorBrush");
        Apply(BackgroundBrushProperty, BackgroundColor, "SurfaceBrush");

        void Apply(DependencyProperty dp, string? hex, string themeKey)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(hex))
                {
                    var brush = new SolidColorBrush((Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
                    brush.Freeze();
                    SetValue(dp, brush);
                    return;
                }
            }
            catch { }
            SetResourceReference(dp, themeKey);
        }
    }

    public string? Source { get => (string?)GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public Brush DotBrush { get => (Brush)GetValue(DotBrushProperty); set => SetValue(DotBrushProperty, value); }
    public Brush BackgroundBrush { get => (Brush)GetValue(BackgroundBrushProperty); set => SetValue(BackgroundBrushProperty, value); }
    public double CellSize { get => (double)GetValue(CellSizeProperty); set => SetValue(CellSizeProperty, value); }
    public bool RoundDots { get => (bool)GetValue(RoundDotsProperty); set => SetValue(RoundDotsProperty, value); }
    public bool Invert { get => (bool)GetValue(InvertProperty); set => SetValue(InvertProperty, value); }
    public double Speed { get => (double)GetValue(SpeedProperty); set => SetValue(SpeedProperty, value); }
    public bool Ripple { get => (bool)GetValue(RippleProperty); set => SetValue(RippleProperty, value); }
    /// <summary>Host pause (e.g. a fullscreen game/app is active).</summary>
    public bool IsPaused { get => (bool)GetValue(IsPausedProperty); set => SetValue(IsPausedProperty, value); }
    public bool AudioReactive { get => (bool)GetValue(AudioReactiveProperty); set => SetValue(AudioReactiveProperty, value); }
    public bool Ascii { get => (bool)GetValue(AsciiProperty); set => SetValue(AsciiProperty, value); }

    /// <summary>Grid cell in DIPs; characters need at least 9 px to read as letters rather than texture.</summary>
    private double EffectiveCell => Ascii ? Math.Max(9, CellSize) : Math.Max(4, CellSize);

    // ASCII mode: density ramp (empty → full) rasterized once per cell size into alpha masks, then stamped per cell,
    // so it costs about the same as the dots.
    private const string AsciiRamp = " .:-=+*#%@";
    private byte[][]? _glyphs;
    private int _glyphSize;

    private byte[][] Glyphs(int size)
    {
        if (_glyphs != null && _glyphSize == size) return _glyphs;
        var face = new Typeface(new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var masks = new byte[AsciiRamp.Length][];
        for (int i = 0; i < AsciiRamp.Length; i++)
        {
            var text = new FormattedText(AsciiRamp[i].ToString(), System.Globalization.CultureInfo.InvariantCulture,
                System.Windows.FlowDirection.LeftToRight, face, size * 1.15, Brushes.White, 1.0);
            var visual = new DrawingVisual();
            using (var g = visual.RenderOpen())
                g.DrawText(text, new Point((size - text.WidthIncludingTrailingWhitespace) / 2, (size - text.Height) / 2));
            var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            var px = new int[size * size];
            rtb.CopyPixels(px, size * 4, 0);
            masks[i] = px.Select(p => (byte)((p >> 24) & 0xFF)).ToArray();
        }
        _glyphSize = size;
        return _glyphs = masks;
    }

    /// <summary>Smoothed audio level 0..1 (fast attack, slow release) and the level last drawn.</summary>
    private double _level, _drawnLevel;

    /// <summary>For the snapshot: draws as if the audio were at this level.</summary>
    public void SetAudioLevelForTest(double level) { _level = level; InvalidateVisual(); }
    public double Contrast { get => (double)GetValue(ContrastProperty); set => SetValue(ContrastProperty, value); }
    public double Detail { get => (double)GetValue(DetailProperty); set => SetValue(DetailProperty, value); }

    private static DependencyProperty Reg(string name, Type type, object? def, bool reload = false, bool retime = false) =>
        DependencyProperty.Register(name, type, typeof(HalftoneView), new FrameworkPropertyMetadata(def,
            FrameworkPropertyMetadataOptions.AffectsRender,
            (d, _) =>
            {
                var v = (HalftoneView)d;
                if (reload) v.Reload();
                else if (retime) v.UpdateClock();
            }));

    private readonly DispatcherTimer _frameTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DispatcherTimer _coverTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private int _cols, _rows;
    private float[] _shown = Array.Empty<float>();
    private float[] _target = Array.Empty<float>();

    // Sources
    private ImageSource? _still;                       // image or built-in gradient (null = gradient)
    private List<(float[] grid, double delayMs)>? _gif;  // pre-sampled GIF frames
    private List<BitmapSource>? _gifFrames;
    private List<double>? _gifDelays;
    private MediaPlayer? _video;
    private double _gifElapsed;
    private int _gifIndex;
    private double _lastTick;
    private bool _covered;

    public HalftoneView()
    {
        SnapsToDevicePixels = true;
        ApplyColors();
        _frameTimer.Tick += (_, _) => Tick();
        _coverTimer.Tick += (_, _) => CheckCovered();
        IsVisibleChanged += (_, _) => UpdateClock();
        Loaded += (_, _) => { Reload(); _coverTimer.Start(); };
        Unloaded += (_, _) => { _frameTimer.Stop(); _coverTimer.Stop(); CloseVideo(); };
        SizeChanged += (_, _) => Reload();
    }

    /// <summary>True while the animation clock is running (diagnostics / snapshot).</summary>
    public bool IsAnimating => _frameTimer.IsEnabled;

    private bool IsStatic => _video == null && _gifFrames == null;

    /// <summary>Sampled luminance per cell, 0 (dark) … 1 (light), row by row (tests).</summary>
    internal float[] TargetGrid => _target;
    internal int Columns => _cols;
    internal int Rows => _rows;

    private void Reload()
    {
        if (!IsLoaded) return;
        CloseVideo();
        _still = null; _gif = null; _gifFrames = null; _gifDelays = null; _gifIndex = 0; _gifElapsed = 0;

        double cell = EffectiveCell;
        _cols = Math.Max(1, (int)(ActualWidth / cell));
        _rows = Math.Max(1, (int)(ActualHeight / cell));
        _target = new float[_cols * _rows];
        _shown = new float[_cols * _rows];

        string? path = Source;
        try
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".gif") LoadGif(path);
                else if (ext is ".mp4" or ".wmv" or ".mov" or ".avi") LoadVideo(path);
                else _still = LoadImage(path);
            }
        }
        catch
        {
            _still = null; _gifFrames = null; CloseVideo();
        }

        if (_gif != null) Array.Copy(_gif[0].grid, _target, _target.Length);
        else if (_video == null) SampleStill();
        Array.Copy(_target, _shown, _shown.Length);
        _lastTick = _clock.Elapsed.TotalMilliseconds;
        UpdateClock();
        InvalidateVisual();
    }

    private static BitmapSource LoadImage(string path)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.DecodePixelWidth = 256;
        bmp.UriSource = new Uri(path);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private void LoadGif(string path)
    {
        var decoder = new GifBitmapDecoder(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        int w = decoder.Frames[0].PixelWidth, h = decoder.Frames[0].PixelHeight;
        if (decoder.Metadata is BitmapMetadata md)
        {
            try
            {
                if (md.GetQuery("/logscrdesc/Width") is ushort lw) w = lw;
                if (md.GetQuery("/logscrdesc/Height") is ushort lh) h = lh;
            }
            catch { }
        }

        // Composite frames cumulatively (frames are often partial updates at an offset).
        var canvas = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        _gif = new List<(float[], double)>();
        foreach (var frame in decoder.Frames)
        {
            if (_gif.Count >= 300) break;
            double left = 0, top = 0, delay = 100;
            if (frame.Metadata is BitmapMetadata fm)
            {
                try
                {
                    if (fm.GetQuery("/imgdesc/Left") is ushort l) left = l;
                    if (fm.GetQuery("/imgdesc/Top") is ushort t) top = t;
                    if (fm.GetQuery("/grctlext/Delay") is ushort d) delay = Math.Max(20, d * 10);
                }
                catch { }
            }
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen()) dc.DrawImage(frame, new Rect(left, top, frame.PixelWidth, frame.PixelHeight));
            canvas.Render(dv);
            var snapshot = new FormatConvertedBitmap(canvas, PixelFormats.Pbgra32, null, 0);
            _gif.Add((Sample(snapshot, w, h), delay));
        }
        _gifFrames = new List<BitmapSource>(); // marker: animated source
        _gifDelays = new List<double>();
        foreach (var f in _gif) _gifDelays.Add(f.delayMs);
    }

    private void LoadVideo(string path)
    {
        _video = new MediaPlayer { IsMuted = true, ScrubbingEnabled = false };
        _video.MediaEnded += (_, _) => { if (_video != null) { _video.Position = TimeSpan.Zero; _video.Play(); } };
        _video.Open(new Uri(path));
        _video.SpeedRatio = Math.Clamp(Speed, 0.25, 3);
        _video.Play();
    }

    private void CloseVideo()
    {
        if (_video == null) return;
        _video.Stop();
        _video.Close();
        _video = null;
    }

    private void SampleStill()
    {
        if (_still != null)
        {
            Array.Copy(Sample(_still, _still.Width, _still.Height), _target, _target.Length);
            return;
        }
        // Built-in source: a soft lit sphere (light upper-left, dark lower-right), so the default widget has depth.
        for (int y = 0; y < _rows; y++)
        {
            for (int x = 0; x < _cols; x++)
            {
                double nx = (x + 0.5) / _cols - 0.5, ny = (y + 0.5) / _rows - 0.5;
                double d = Math.Sqrt(nx * nx + ny * ny) * 2.1;
                double light = Math.Clamp(1 - d, 0, 1);
                double shade = Math.Clamp(0.5 + (nx + ny) * 0.9, 0, 1);
                _target[y * _cols + x] = (float)Math.Clamp(1 - light * (1 - shade * 0.85), 0, 1);
            }
        }
    }

    /// <summary>Supersampling factor: each cell is rendered as SS×SS pixels and averaged (area sampling, not one point).</summary>
    private const int SS = 4;

    /// <summary>Scales the source to the grid (UniformToFill) and returns per-cell luminance 0 (dark) … 1 (light).</summary>
    private float[] Sample(object source, double srcW, double srcH)
    {
        int w0 = _cols * SS, h0 = _rows * SS;
        var rtb = new RenderTargetBitmap(w0, h0, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(SS, SS));
            double scale = Math.Max(_cols / Math.Max(1, srcW), _rows / Math.Max(1, srcH));
            double w = srcW * scale, h = srcH * scale;
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, _cols, _rows));
            if (source is Drawing drawing) dc.DrawDrawing(drawing);
            else if (source is ImageSource image) dc.DrawImage(image, new Rect((_cols - w) / 2, (_rows - h) / 2, w, h));
            dc.Pop();
        }
        rtb.Render(dv);
        return Luminance(rtb);
    }

    private float[] Luminance(BitmapSource bmp)
    {
        int w0 = _cols * SS;
        var px = new byte[w0 * _rows * SS * 4];
        bmp.CopyPixels(px, w0 * 4, 0);
        var result = new float[_cols * _rows];
        const float inv = 1f / (SS * SS * 255f);
        for (int gy = 0; gy < _rows; gy++)
        {
            int shift = (gy & 1) * SS / 2; // odd rows sit half a cell to the right (hexagonal grid)
            for (int gx = 0; gx < _cols; gx++)
            {
                float sum = 0;
                for (int sy = 0; sy < SS; sy++)
                {
                    int rowStart = (gy * SS + sy) * w0;
                    for (int sx = 0; sx < SS; sx++)
                    {
                        int o = (rowStart + Math.Min(w0 - 1, gx * SS + sx + shift)) * 4;
                        sum += 0.0722f * px[o] + 0.7152f * px[o + 1] + 0.2126f * px[o + 2];
                    }
                }
                result[gy * _cols + gx] = sum * inv;
            }
        }
        Tone(result);
        Enhance(result);
        return result;
    }

    /// <summary>
    /// Levels: stretch the 2nd–98th percentile to 0..1 (a few specks don't flatten the range), then a gamma that
    /// opens the midtones so faces and hair keep separate tones instead of merging into one dark mass.
    /// </summary>
    private void Tone(float[] v)
    {
        if (v.Length < 4) return;
        var sorted = (float[])v.Clone();
        Array.Sort(sorted);
        float lo = sorted[(int)(sorted.Length * 0.02)], hi = sorted[(int)(sorted.Length * 0.98)];
        if (hi - lo < 0.04f) return;
        float k = 1f / (hi - lo);
        float curve = (float)((Math.Clamp(Contrast, 0, 1) - 0.5) * 2); // -1 flat … +1 strong S-curve
        // Light dots draw light areas, which saturate first: a gamma above 1 keeps shading on faces and shirts.
        // Dark dots draw dark areas: below 1 opens the shadows.
        float gamma = DotsAreLight() ? 1.35f : 0.8f;
        for (int i = 0; i < v.Length; i++)
        {
            float x = MathF.Pow(Math.Clamp((v[i] - lo) * k, 0f, 1f), gamma);
            v[i] = Math.Clamp(x + curve * (x * x * (3 - 2 * x) - x), 0f, 1f);
        }
    }

    /// <summary>
    /// Detail: unsharp mask (value minus its 3×3 blur, amplified) plus Sobel edges drawn as darker ink, so contours
    /// survive at a few dozen cells across.
    /// </summary>
    private void Enhance(float[] v)
    {
        float d = (float)Math.Clamp(Detail, 0, 1);
        if (d <= 0.01f || _cols < 3 || _rows < 3) return;
        int w = _cols, h = _rows;
        var src = (float[])v.Clone();
        float At(int x, int y) => src[Math.Clamp(y, 0, h - 1) * w + Math.Clamp(x, 0, w - 1)];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float blur = 0;
                for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++) blur += At(x + i, y + j);
                blur /= 9f;
                float gx = At(x + 1, y - 1) + 2 * At(x + 1, y) + At(x + 1, y + 1) - At(x - 1, y - 1) - 2 * At(x - 1, y) - At(x - 1, y + 1);
                float gy = At(x - 1, y + 1) + 2 * At(x, y + 1) + At(x + 1, y + 1) - At(x - 1, y - 1) - 2 * At(x, y - 1) - At(x + 1, y - 1);
                float edge = Math.Min(1f, MathF.Sqrt(gx * gx + gy * gy) * 0.25f);
                float c = src[y * w + x];
                v[y * w + x] = Math.Clamp(c + 1.6f * d * (c - blur) - 0.55f * d * edge, 0f, 1f);
            }
        }
    }

    private void SampleVideo()
    {
        if (_video == null || _video.NaturalVideoWidth == 0) return;
        double w = _video.NaturalVideoWidth, h = _video.NaturalVideoHeight;
        double scale = Math.Max(_cols / w, _rows / h);
        var drawing = new VideoDrawing
        {
            Player = _video,
            Rect = new Rect((_cols - w * scale) / 2, (_rows - h * scale) / 2, w * scale, h * scale),
        };
        Array.Copy(Sample(drawing, _cols, _rows), _target, _target.Length);
    }

    private void UpdateClock()
    {
        bool run = IsLoaded && IsVisible && !IsPaused && !_covered && (!IsStatic || Ripple || AudioReactive);
        // Moving sources at ~30 fps; the ripple on a still image is slow, 20 fps is enough.
        _frameTimer.Interval = TimeSpan.FromMilliseconds(IsStatic ? 50 : 33);
        if (run && !_frameTimer.IsEnabled) { _lastTick = _clock.Elapsed.TotalMilliseconds; _frameTimer.Start(); }
        else if (!run && _frameTimer.IsEnabled) _frameTimer.Stop();

        if (_video != null)
        {
            if (run) { _video.SpeedRatio = Math.Clamp(Speed, 0.25, 3); _video.Play(); }
            else _video.Pause();
        }
        if (!run) InvalidateVisual();
    }

    private void Tick()
    {
        double now = _clock.Elapsed.TotalMilliseconds;
        double dt = Math.Min(100, now - _lastTick);
        _lastTick = now;

        if (_gif != null && _gifDelays != null)
        {
            _gifElapsed += dt * Math.Clamp(Speed, 0.25, 3);
            while (_gifElapsed >= _gifDelays[_gifIndex])
            {
                _gifElapsed -= _gifDelays[_gifIndex];
                _gifIndex = (_gifIndex + 1) % _gif.Count;
            }
            Array.Copy(_gif[_gifIndex].grid, _target, _target.Length);
        }
        else if (_video != null)
        {
            SampleVideo();
        }

        if (AudioReactive)
        {
            // Perceived loudness grows ~ with the square root of the peak; fast attack, ~0.4 s release.
            // Below ~-50 dB is silence (the meter reports tiny non-zero values with nothing audible).
            float raw = WinDock.Services.AudioLevelMeter.Peak();
            double peak = raw < 0.003f ? 0 : Math.Sqrt(raw);
            _level = peak > _level ? _level + (peak - _level) * 0.6 : _level * Math.Pow(0.2, dt / 400);
            if (_level < 0.04) _level = 0;
            MaxPeakSeen = Math.Max(MaxPeakSeen, raw);
        }
        else _level = 0;

        // Still image, no ripple, silence and nothing left to fade: skip the redraw (the meter read is all it costs).
        if (IsStatic && !Ripple && _level == 0 && _drawnLevel == 0) return;

        // Ease toward the new frame: the dots "breathe" instead of popping.
        for (int i = 0; i < _shown.Length; i++) _shown[i] += (_target[i] - _shown[i]) * 0.35f;
        InvalidateVisual();
    }

    private void CheckCovered()
    {
        bool covered = false;
        try
        {
            if (IsVisible && PresentationSource.FromVisual(this) != null)
            {
                // Covered = another app's window is on top at the center and at two opposite corners.
                int hits = 0;
                foreach (var p in new[] { new Point(ActualWidth / 2, ActualHeight / 2), new Point(8, 8), new Point(ActualWidth - 8, ActualHeight - 8) })
                {
                    var sp = PointToScreen(p);
                    IntPtr root = GetAncestor(WindowFromPoint(new POINT { X = (int)sp.X, Y = (int)sp.Y }), 2 /* GA_ROOT */);
                    GetWindowThreadProcessId(root, out uint pid);
                    if (root != IntPtr.Zero && pid != (uint)Environment.ProcessId && !IsDesktop(root)) hits++;
                }
                covered = hits == 3;
            }
        }
        catch { covered = false; }

        if (covered != _covered)
        {
            _covered = covered;
            UpdateClock();
        }
    }

    private static bool IsDesktop(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder(64);
        GetClassName(hwnd, sb, sb.Capacity);
        string c = sb.ToString();
        return c is "Progman" or "WorkerW" or "Shell_TrayWnd";
    }

    private const double DeadZone = 0.1;

    private static double Lum(Color c) => 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;

    private bool DotsAreLight() =>
        Lum((DotBrush as SolidColorBrush)?.Color ?? Colors.White) > Lum((BackgroundBrush as SolidColorBrush)?.Color ?? Colors.Black);

    private WriteableBitmap? _bitmap;
    private int[]? _pixels;

    /// <summary>
    /// Rasterizes the dots straight into a WriteableBitmap (anti-aliased coverage per pixel). Far cheaper than letting
    /// WPF tessellate ~1000 vector circles every frame: the compositor only uploads one small texture.
    /// </summary>
    /// <summary>Frames drawn so far (snapshot check that silence draws nothing).</summary>
    public int RenderCount { get; private set; }
    public float MaxPeakSeen { get; private set; }

    protected override void OnRender(DrawingContext dc)
    {
        RenderCount++;
        var bounds = new Rect(0, 0, ActualWidth, ActualHeight);
        if (_cols == 0 || _shown.Length != _cols * _rows || ActualWidth < 1 || ActualHeight < 1)
        {
            dc.DrawRectangle(BackgroundBrush, null, bounds);
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        int pw = Math.Max(1, (int)Math.Round(ActualWidth * dpi.DpiScaleX));
        int ph = Math.Max(1, (int)Math.Round(ActualHeight * dpi.DpiScaleY));
        if (_bitmap == null || _bitmap.PixelWidth != pw || _bitmap.PixelHeight != ph)
        {
            _bitmap = new WriteableBitmap(pw, ph, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32, null);
            _pixels = new int[pw * ph];
        }

        Color bg = (BackgroundBrush as SolidColorBrush)?.Color ?? Colors.Black;
        Color fg = (DotBrush as SolidColorBrush)?.Color ?? Colors.White;
        int bgPx = Pack(bg), fgA = fg.A;
        Array.Fill(_pixels!, bgPx);

        double scale = dpi.DpiScaleX;
        double cell = EffectiveCell * scale;
        double ox = (pw - _cols * cell) / 2, oy = (ph - _rows * cell) / 2;
        bool ripple = Ripple && IsStatic;
        double t = _clock.Elapsed.TotalSeconds * Math.Clamp(Speed, 0.25, 3);
        double cx = _cols / 2.0, cy = _rows / 2.0;
        bool round = RoundDots;
        bool ascii = Ascii;
        int gsz = Math.Max(3, (int)Math.Round(cell));
        byte[][]? glyphs = ascii ? Glyphs(gsz) : null;
        double level = _level;
        _drawnLevel = level;
        // Dot size follows the tone the dot color stands for: light dots on a dark background draw light areas
        // (positive image); dark dots on a light background draw dark areas. Invert flips it.
        bool invert = Invert ^ DotsAreLight();

        for (int gy = 0; gy < _rows; gy++)
        {
            for (int gx = 0; gx < _cols; gx++)
            {
                double v = _shown[gy * _cols + gx];
                double f = invert ? v : 1 - v;
                if (ripple)
                {
                    double d = Math.Sqrt((gx - cx) * (gx - cx) + (gy - cy) * (gy - cy));
                    f += 0.16 * Math.Sin(d * 0.55 - t * 2.4);
                }
                if (level > 0)
                {
                    // Music: every dot swells with the level, plus a ring that pushes outward from the center on beats.
                    double d = Math.Sqrt((gx - cx) * (gx - cx) + (gy - cy) * (gy - cy));
                    f = f * (1 + 0.55 * level) + 0.22 * level * Math.Max(0, Math.Sin(d * 0.45 - t * 5));
                }
                // Dead zone: near-empty tones draw nothing (a pale wall disappears instead of turning into mid dots).
                f = Math.Clamp((f - DeadZone) / (1 - DeadZone), 0, 1);
                if (f <= 0) continue;
                if (glyphs != null)
                {
                    // Square grid (characters don't interleave well); denser character for a stronger tone.
                    int gi = (int)Math.Round(f * (AsciiRamp.Length - 1));
                    if (gi <= 0) continue;
                    var mask = glyphs[gi];
                    int gx0 = (int)(ox + gx * cell), gy0 = (int)(oy + gy * cell);
                    for (int y = 0; y < gsz; y++)
                    {
                        int sy = gy0 + y;
                        if (sy < 0 || sy >= ph) continue;
                        int row = sy * pw, mrow = y * gsz;
                        for (int x = 0; x < gsz; x++)
                        {
                            int sx = gx0 + x;
                            byte m = mask[mrow + x];
                            if (m == 0 || sx < 0 || sx >= pw) continue;
                            _pixels![row + sx] = Blend(bg, fg, m / 255.0 * fgA / 255.0);
                        }
                    }
                    continue;
                }
                // Radius ∝ √f, so the dot's area (not its width) follows the tone.
                double r = cell * 0.5 * Math.Sqrt(f) * 0.98;
                if (r < 0.35) continue;
                // Hexagonal grid: odd rows shifted half a cell, which reads smoother than a square grid.
                double px = ox + (gx + 0.5 + (gy & 1) * 0.5) * cell, py = oy + (gy + 0.5) * cell;
                int x0 = Math.Max(0, (int)(px - r - 1)), x1 = Math.Min(pw - 1, (int)(px + r + 1));
                int y0 = Math.Max(0, (int)(py - r - 1)), y1 = Math.Min(ph - 1, (int)(py + r + 1));
                for (int y = y0; y <= y1; y++)
                {
                    double dy = y + 0.5 - py;
                    int row = y * pw;
                    for (int x = x0; x <= x1; x++)
                    {
                        double dx = x + 0.5 - px;
                        double cover = round
                            ? r + 0.5 - Math.Sqrt(dx * dx + dy * dy)
                            : Math.Min(r + 0.5 - Math.Abs(dx), r + 0.5 - Math.Abs(dy));
                        if (cover <= 0) continue;
                        double a = Math.Min(1, cover) * fgA / 255.0;
                        _pixels![row + x] = Blend(bg, fg, a);
                    }
                }
            }
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, pw, ph), _pixels, pw * 4, 0);
        dc.DrawImage(_bitmap, bounds);
    }

    private static int Pack(Color c) => (c.A << 24) | (c.R * c.A / 255 << 16) | (c.G * c.A / 255 << 8) | (c.B * c.A / 255);

    private static int Blend(Color bg, Color fg, double a)
    {
        byte A = (byte)(bg.A + (255 - bg.A) * a);
        byte R = (byte)(bg.R + (fg.R - bg.R) * a), G = (byte)(bg.G + (fg.G - bg.G) * a), B = (byte)(bg.B + (fg.B - bg.B) * a);
        return Pack(Color.FromArgb(A, R, G, B));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder sb, int max);
}
