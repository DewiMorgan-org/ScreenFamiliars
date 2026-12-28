using System.IO;
using System.Windows.Media;
using J = System.Text.Json.JsonElement;
using Kind = System.Text.Json.JsonValueKind;
using static System.Math;

namespace ScreenFamiliars;

static class SpineFields
{
    internal static J Field(this J obj, string name) => obj.ValueKind == Kind.Object && obj.TryGetProperty(name, out var v) ? v : default;
    internal static string Str(this J obj, string name, string fallback = "") => obj.Field(name).ValueKind == Kind.String ? obj.Field(name).GetString()! : fallback;
    internal static double Num(this J obj, string name, double fallback = 0) => obj.Field(name).ValueKind == Kind.Number ? Number(obj.Field(name)) : fallback;
    internal static double Number(this J v) => v.GetDouble() is double d && Abs(d) <= 1e8 ? d : throw new InvalidDataException("Number outside supported range.");
    internal static IEnumerable<J> Items(this J obj) => obj.ValueKind == Kind.Array ? obj.EnumerateArray() : [];
    internal static Color Tint(this J obj) => obj.Str("color", "ffffffff") is string s && s.Length == 8 ?
        Color.FromArgb(Convert.ToByte(s[6..], 16), Convert.ToByte(s[..2], 16), Convert.ToByte(s[2..4], 16), Convert.ToByte(s[4..6], 16)) : Colors.White;
    internal static double Duration(J root)
    {
        double max = 0;
        if (root.ValueKind == Kind.Object)
            foreach (var p in root.EnumerateObject()) max = Max(max, p.Name == "time" && p.Value.ValueKind == Kind.Number ? p.Value.Number() : Duration(p.Value));
        if (root.ValueKind == Kind.Array)
            foreach (var v in root.EnumerateArray()) max = Max(max, Duration(v));
        return max;
    }
}

// Spine 4 exports absolute Bezier control points (seconds, value), one set
// per channel. Invert the time component before interpolating the value.
readonly record struct SpanKeys(J From, J To, double Time)
{
    internal static SpanKeys At(J keys, double time)
    {
        J last = default;
        if (keys.ValueKind == Kind.Array)
            foreach (var key in keys.EnumerateArray())
            {
                if (key.Num("time") > time) return new(last, key, time);
                last = key;
            }
        return new(last, default, time);
    }
    internal bool Active => From.ValueKind == Kind.Object;
    static double Cubic(double a, double b, double c, double d, double t)
    {
        double u = 1 - t;
        return a * u * u * u + 3 * b * t * u * u + 3 * c * t * t * u + d * t * t * t;
    }
    double Mix(double a, double b, int channel)
    {
        if (To.ValueKind != Kind.Object || From.Str("curve") == "stepped") return a;
        double start = From.Num("time"), end = To.Num("time");
        J curve = From.Field("curve");
        int k = channel * 4;
        if (curve.ValueKind != Kind.Array || curve.GetArrayLength() < k + 4)
            return a + (b - a) * Clamp((Time - start) / Max(1e-9, end - start), 0, 1);
        double x1 = curve[k].Number(), x2 = curve[k + 2].Number(), lo = 0, hi = 1;
        for (int i = 0; i < 14; i++)
        {
            double t = (lo + hi) / 2;
            if (Cubic(start, x1, x2, end, t) < Time) lo = t; else hi = t;
        }
        return Cubic(a, curve[k + 1].Number(), curve[k + 3].Number(), b, (lo + hi) / 2);
    }
    internal double Value(string name = "value", int channel = 0, double fallback = 0) => Active ?
        Mix(From.Num(name, fallback), To.Num(name, fallback), channel) : fallback;
    internal Color Rgba(Color fallback)
    {
        if (!Active) return fallback;
        var a = From.Tint(); var b = To.Tint();
        var sample = this;
        byte Channel(int x, int y, int k) => (byte)Clamp(Round(255 * sample.Mix(x / 255d, y / 255d, k)), 0, 255);
        return Color.FromArgb(Channel(a.A, b.A, 3), Channel(a.R, b.R, 0), Channel(a.G, b.G, 1), Channel(a.B, b.B, 2));
    }
    internal double[]? Deform(int count)
    {
        if (!Active) return null;
        var values = new double[count];
        void Apply(J key, double amount)
        {
            int i = (int)key.Num("offset");
            foreach (var v in key.Field("vertices").Items()) values[i++] += v.Number() * amount;
        }
        double blend = Mix(0, 1, 0);
        Apply(From, 1 - blend); Apply(To, blend);
        return values;
    }
}
