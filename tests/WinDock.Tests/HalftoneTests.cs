using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WinDock.Controls;
using Brushes = System.Windows.Media.Brushes;
using Xunit;

namespace WinDock.Tests;

public class HalftoneTests
{
    /// <summary>Hosts the view off-screen so it loads and samples its source like in the widget.</summary>
    private static HalftoneView Host(string? source, Action<HalftoneView>? setup = null)
    {
        var view = new HalftoneView { Width = 180, Height = 120, Source = source };
        setup?.Invoke(view);
        var window = new Window
        {
            WindowStyle = WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
            Left = -32000, Top = -32000, SizeToContent = SizeToContent.WidthAndHeight, Content = view,
        };
        window.Show();
        Sta.Pump(300);
        return view;
    }

    private static string HalfBlackImage()
    {
        string path = Path.Combine(Path.GetTempPath(), "windock-halftone-" + Guid.NewGuid().ToString("N")[..8] + ".png");
        var rtb = new RenderTargetBitmap(200, 100, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, 100, 100));
            dc.DrawRectangle(Brushes.White, null, new Rect(100, 0, 100, 100));
        }
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using (var f = File.Create(path)) enc.Save(f);
        return path;
    }

    private static (double Left, double Right) Halves(HalftoneView v)
    {
        double left = 0, right = 0;
        int n = 0;
        for (int y = 0; y < v.Rows; y++)
        {
            for (int x = 0; x < v.Columns / 2; x++)
            {
                left += v.TargetGrid[y * v.Columns + x];
                right += v.TargetGrid[y * v.Columns + v.Columns - 1 - x];
                n++;
            }
        }
        return (left / n, right / n);
    }

    [Fact]
    public void Image_is_sampled_dark_to_light() => Sta.Run(() =>
    {
        string img = HalfBlackImage();
        try
        {
            var v = Host(img);
            Assert.True(v.Columns > 4 && v.Rows > 2);
            Assert.Equal(v.Columns * v.Rows, v.TargetGrid.Length);
            var (left, right) = Halves(v);
            Assert.True(left < 0.3, $"black half should be dark, got {left:0.00}");
            Assert.True(right > 0.7, $"white half should be light, got {right:0.00}");
        }
        finally { File.Delete(img); }
    });

    [Fact]
    public void Missing_source_falls_back_to_the_built_in_sphere() => Sta.Run(() =>
    {
        var v = Host(Path.Combine(Path.GetTempPath(), "nao-existe.png"));
        Assert.Contains(v.TargetGrid, c => c < 0.5f);
        Assert.Contains(v.TargetGrid, c => c > 0.5f);
        Assert.All(v.TargetGrid, c => Assert.InRange(c, 0f, 1f));
    });

    [Fact]
    public void Bigger_cells_mean_a_coarser_grid() => Sta.Run(() =>
    {
        int fine = Host(null, v => v.CellSize = 6).Columns;
        int coarse = Host(null, v => v.CellSize = 14).Columns;
        Assert.True(coarse < fine, $"{coarse} should be < {fine}");
    });
}
