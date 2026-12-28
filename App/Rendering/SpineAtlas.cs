using System.IO;
using System.Text;
using System.Windows;

namespace ScreenFamiliars;

sealed record AtlasPart(Texture Page, int X, int Y, int W, int H, int Left, int Bottom, int FullW, int FullH, int Angle, double ScaleX, double ScaleY)
{
    // Spine UVs address the original, untrimmed source in top-down image space.
    internal Point Pixel(double u, double v)
    {
        double x = u * FullW - Left, y = v * FullH - (FullH - H - Bottom);
        Point pos = Angle switch
        {
            90 => new(X + y, Y + W - x),
            180 => new(X + W - x, Y + H - y),
            270 => new(X + H - y, Y + x),
            _ => new(X + x, Y + y)
        };
        return new(pos.X * ScaleX, pos.Y * ScaleY);
    }
}

sealed class SpineAtlas : Dictionary<string, AtlasPart>
{
    internal SpineAtlas(string atlas, Func<string, bool, int, Texture> open)
    {
        var lines = atlas.Replace("\r", "").TrimStart('\uFEFF').Split('\n');
        int i = 0, budget = 24 * 1024 * 1024, pages = 0;
        Dictionary<string, string> Fields()
        {
            var fields = new Dictionary<string, string>();
            while (i < lines.Length && lines[i].IndexOf(':') is int colon && colon >= 0)
            {
                string line = lines[i++];
                fields[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
            return fields;
        }
        static int[] Numbers(string values) => values.Split(',').Select(int.Parse).ToArray();
        while (i < lines.Length)
        {
            string page = lines[i++].Trim();
            if (page.Length == 0) continue;
            if (++pages > 8 || page.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !page.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Expected up to eight sibling PNG files.");
            var header = Fields();

            var tex = open(page, header.GetValueOrDefault("pma") == "true", budget);
            budget -= tex.Width * tex.Height;
            var size = header.TryGetValue("size", out var dims) ? Numbers(dims) : [tex.Width, tex.Height];
            if (size.Length != 2 || size.Any(x => x <= 0 || x > 65536)) throw new InvalidDataException("Bad page size.");
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]))
            {
                string name = lines[i++].Trim();
                var f = Fields();
                var b = Numbers(f.TryGetValue("bounds", out var bounds) ? bounds : f["xy"] + "," + f["size"]);
                var trim = Numbers(f.TryGetValue("offsets", out var offsets) ? offsets :
                    f.GetValueOrDefault("offset", "0,0") + "," + f.GetValueOrDefault("orig", $"{b[2]},{b[3]}"));
                int angle = f.GetValueOrDefault("rotate") switch
                { "true" or "90" => 90, "180" => 180, "270" => 270, null or "false" or "0" => 0, _ => throw new InvalidDataException("Unexpected atlas angle.") };
                bool turn = angle is 90 or 270;
                if (b.Length != 4 || trim.Length != 4 || b.Concat(trim).Any(n => n < 0 || n > 65536) ||
                    b[2] == 0 || b[3] == 0 || trim[2] == 0 || trim[3] == 0 ||
                    b[0] + (turn ? b[3] : b[2]) > size[0] || b[1] + (turn ? b[2] : b[3]) > size[1])
                    throw new InvalidDataException($"Bad atlas bounds for {name}.");
                Add(name, new(tex, b[0], b[1], b[2], b[3], trim[0], trim[1], trim[2], trim[3], angle, (double)tex.Width / size[0], (double)tex.Height / size[1]));
            }
        }
        if (Count == 0) throw new InvalidDataException("Empty atlas.");
    }
}
