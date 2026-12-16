using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Color = System.Windows.Media.Color;

namespace WinDock.Services;

/// <summary>
/// Accent color taken from the desktop wallpaper: the dominant vivid hue (12 hue buckets weighted by saturation ×
/// brightness over a 64 px thumbnail), then brought into a range that reads well on the dark UI. Returns null for
/// grayscale/very dark wallpapers, so the user's accent stays.
/// </summary>
public static class WallpaperAccent
{
    private const uint SPI_GETDESKWALLPAPER = 0x0073;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfo(uint action, uint param, StringBuilder? pv, uint winIni);

    public static string? CurrentWallpaperPath()
    {
        var sb = new StringBuilder(520);
        return SystemParametersInfo(SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0) && File.Exists(sb.ToString()) ? sb.ToString() : null;
    }

    public static Color? FromImage(string path)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(path);
            bmp.DecodePixelWidth = 64;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.EndInit();
            var src = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
            int w = src.PixelWidth, h = src.PixelHeight;
            var px = new byte[w * h * 4];
            src.CopyPixels(px, w * 4, 0);

            var weight = new double[12];
            var sum = new double[12, 3];
            double total = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double b = px[i] / 255.0, g = px[i + 1] / 255.0, r = px[i + 2] / 255.0;
                double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
                double v = max, s = max <= 0 ? 0 : (max - min) / max;
                total += 1;
                if (v < 0.15 || s < 0.25) continue;
                double hue = Hue(r, g, b, max, min);
                int k = (int)(hue / 30) % 12;
                double wgt = s * v * s; // favor saturated colors
                weight[k] += wgt;
                sum[k, 0] += r * wgt; sum[k, 1] += g * wgt; sum[k, 2] += b * wgt;
            }
            int best = 0;
            for (int k = 1; k < 12; k++) if (weight[k] > weight[best]) best = k;
            if (total == 0 || weight[best] / total < 0.01) return null; // grayscale or nearly so

            double R = sum[best, 0] / weight[best], G = sum[best, 1] / weight[best], B = sum[best, 2] / weight[best];
            return Readable(R, G, B);
        }
        catch { return null; }
    }

    private static double Hue(double r, double g, double b, double max, double min)
    {
        double d = max - min;
        if (d <= 0) return 0;
        double h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h *= 60;
        return h < 0 ? h + 360 : h;
    }

    /// <summary>HSL with saturation ≥ 0.55 and lightness in 0.55–0.66: vivid but readable on graphite.</summary>
    private static Color Readable(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double h = Hue(r, g, b, max, min) / 360, l = (max + min) / 2;
        double s = max == min ? 0 : l > 0.5 ? (max - min) / (2 - max - min) : (max - min) / (max + min);
        s = Math.Max(s, 0.55);
        l = Math.Clamp(l, 0.55, 0.66);
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
        static double C(double p, double q, double t)
        {
            if (t < 0) t += 1; if (t > 1) t -= 1;
            return t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
        }
        return Color.FromRgb((byte)Math.Round(C(p, q, h + 1.0 / 3) * 255), (byte)Math.Round(C(p, q, h) * 255), (byte)Math.Round(C(p, q, h - 1.0 / 3) * 255));
    }
}
