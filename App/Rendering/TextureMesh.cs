using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static System.Math;

namespace ScreenFamiliars;

sealed record Texture(int Width, int Height, byte[] Data);

// Shared by imported skeletons and native cloth. A top-left edge convention
// prevents shared diagonals from accumulating alpha or leaving cracks.
sealed class TextureMesh(int width, int height)
{
    internal readonly byte[] Pixels = new byte[width * height * 4];
    WriteableBitmap? bitmap;
    long budget;
    internal void Begin() { Array.Clear(Pixels); budget = 32_000_000L * Math.Clamp((Max(width, height) + 503) / 504, 1, 8); }
    internal BitmapSource Finish()
    {
        bitmap ??= new(width, height, 96, 96, PixelFormats.Pbgra32, null);
        bitmap.WritePixels(new(0, 0, width, height), Pixels, width * 4, 0);
        return bitmap;
    }
    static double Edge(Point a, Point b, double x, double y) => (b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X);
    static bool Open(Point a, Point b) => a.Y > b.Y || (a.Y == b.Y && a.X < b.X);
    internal void Triangle(Texture page, Point a, Point b, Point c, Point u, Point v, Point w, Color tint)
    {
        double area = Edge(a, b, c.X, c.Y);
        if (!double.IsFinite(area) || Abs(area) < .00001 || tint.A == 0) return;
        if (area < 0) { (b, c) = (c, b); (v, w) = (w, v); area = -area; }
        int x0 = (int)Clamp(Floor(Min(a.X, Min(b.X, c.X))), 0, width), x1 = (int)Clamp(Ceiling(Max(a.X, Max(b.X, c.X))), 0, width);
        int y0 = (int)Clamp(Floor(Min(a.Y, Min(b.Y, c.Y))), 0, height), y1 = (int)Clamp(Ceiling(Max(a.Y, Max(b.Y, c.Y))), 0, height);
        budget -= (long)(x1 - x0) * (y1 - y0);
        if (budget < 0) throw new InvalidDataException("Excessive overlapping triangles.");
        bool ab = Open(a, b), bc = Open(b, c), ca = Open(c, a);
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                double i = Edge(b, c, x + .5, y + .5), j = Edge(c, a, x + .5, y + .5), k = Edge(a, b, x + .5, y + .5);
                if (i < 0 || j < 0 || k < 0 || (i == 0 && bc) || (j == 0 && ca) || (k == 0 && ab)) continue;
                double tx = (u.X * i + v.X * j + w.X * k) / area, ty = (u.Y * i + v.Y * j + w.Y * k) / area;
                if (!(tx >= 0 && tx < page.Width && ty >= 0 && ty < page.Height)) continue;
                double sx = Clamp(tx - .5, 0, page.Width - 1), sy = Clamp(ty - .5, 0, page.Height - 1);
                int px = (int)sx, py = (int)sy, src = (py * page.Width + px) * 4, dst = (y * width + x) * 4;
                int dx = px + 1 < page.Width ? 4 : 0, dy = py + 1 < page.Height ? page.Width * 4 : 0;
                int fx = (int)((sx - px) * 256), fy = (int)((sy - py) * 256);
                byte[] input = page.Data;
                int Sample(int ch)
                {
                    int pos = src + ch;
                    int upper = input[pos] * (256 - fx) + input[pos + dx] * fx;
                    int lower = input[pos + dy] * (256 - fx) + input[pos + dx + dy] * fx;
                    return (upper * (256 - fy) + lower * fy + 32768) >> 16;
                }
                int alpha = (Sample(3) * tint.A + 127) / 255;
                if (alpha == 0) continue;
                int inv = 255 - alpha;
                for (int ch = 0; ch < 3; ch++)
                {
                    int color = ch == 0 ? tint.B : ch == 1 ? tint.G : tint.R;
                    Pixels[dst + ch] = (byte)Min(255, (Sample(ch) * tint.A * color + 32512) / 65025 + (Pixels[dst + ch] * inv + 127) / 255);
                }
                Pixels[dst + 3] = (byte)(alpha + (Pixels[dst + 3] * inv + 127) / 255);
            }
    }
}
