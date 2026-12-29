using System.Collections.Concurrent;

namespace ScreenFamiliars;

// One logical pixel per desktop unit. Compare painted pixels, not the padded
// window rectangle or the number of texels packed into a source atlas.
static class VillaComparison
{
    const int Samples = 16;
    internal readonly record struct Ink(int Width, int Height, int Area, bool Edge);
    internal static Ink Measure(ReadOnlySpan<byte> pixels, int width, int height)
    {
        if (pixels.Length != checked(width * height * 4)) throw new InvalidDataException("Unexpected frame size.");
        int left = width, right = -1, top = height, bottom = -1, area = 0;
        for (int y = 0, i = 3; y < height; y++)
        for (int x = 0; x < width; x++, i += 4)
        {
            if (pixels[i] < 16) continue; // Ignore nearly transparent antialiasing.
            left = Math.Min(left, x);
            right = Math.Max(right, x);
            top = Math.Min(top, y);
            bottom = y;
            area++;
        }
        return area == 0 ? default : new(right - left + 1, bottom - top + 1, area,
            left == 0 || top == 0 || right == width - 1 || bottom == height - 1);
    }

    static Ink Paint(Player scene, string clip, double seconds)
    {
        scene.Paint(clip, seconds);
        return Measure(scene.Frame, scene.PixelWidth, scene.PixelHeight);
    }

    // Symmetric thresholds, independent of which renderer is the reference.
    static bool Diff(int a, int b, double factor) => Math.Max(a, b) >= factor * Math.Min(a, b) && a != b;
    internal static bool Significant(Ink a, Ink b) =>
        Diff(a.Width, b.Width, 1.2) || Diff(a.Height, b.Height, 1.2) || Diff(a.Area, b.Area, 1.35);

    static double Median(IEnumerable<int> values)
    {
        var sorted = values.Order().ToArray();
        return (sorted[Samples / 2 - 1] + sorted[Samples / 2]) / 2d;
    }
    static string Summary(Ink[] frames) => FormattableString.Invariant(
        $"{Median(frames.Select(f => f.Width))},{Median(frames.Select(f => f.Height))},{Median(frames.Select(f => f.Area))},{frames.Count(f => f.Edge)},{frames.Count(f => f.Area == 0)}");

    internal static int Run()
    {
        var entries = new Library(new(), true).Items.Where(e => e.Game.Id == "HornyVilla").ToArray();
        if (entries.Length == 0) throw new InvalidOperationException("Horny Villa was not found.");
        var rows = new ConcurrentBag<(string Key, string Status, string Csv)>();
        Parallel.ForEach(entries, new ParallelOptions { MaxDegreeOfParallelism = 4 }, entry =>
        {
            void Record(int model, int clip, string status, string values = ",,,,,,,,,,")
            {
                string key = $"{entry.Category},{entry.Id},{model},{clip}";
                rows.Add((key, status, $"{key},{status},{values}"));
            }
            void Error(int model, Exception ex)
            {
                Console.Error.WriteLine($"{entry.Key} model {model}: {ex.GetBaseException().Message}");
                Record(model, 0, "error");
            }
            try
            {
                var bundle = new Bundle(entry.FileName);
                var models = bundle.Models;
                if (models.Length == 0) throw new InvalidDataException("No model");
                for (int m = 0; m < models.Length; m++)
                {
                    try
                    {
                        string name = models[m];
                        var native = bundle.Load(name, true);
                        if (native is not InstalledPlayer) throw new InvalidDataException("Unexpected fallback.");
                        Player? local = null;
                        string unavailable = "native-only";
                        if (!Bundle.RequiresNative(name))
                        {
                            try { local = bundle.Load(name, false); }
                            catch (InvalidDataException ex)
                            {
                                unavailable = "local-error";
                                Console.Error.WriteLine($"{entry.Key} model {m + 1}: {ex.Message}");
                            }
                            if (local is not (null or JsonPlayer)) throw new InvalidDataException("Unexpected native pose.");
                        }
                        int clipNumber = 0;
                        var clips = native.Animations.Keys.AsEnumerable();
                        if (local != null) clips = clips.Union(local.Animations.Keys);
                        foreach (var clip in clips.Order(StringComparer.Ordinal))
                        {
                            clipNumber++;
                            if (local == null)
                            {
                                var frames = new Ink[Samples];
                                for (int i = 0; i < Samples; i++)
                                    frames[i] = Paint(native, clip, native.Animations[clip] * i / Samples);
                                Record(m + 1, clipNumber, frames.Any(f => f.Area == 0) ? "blank" : unavailable,
                                    ",,,,,," + Summary(frames));
                                continue;
                            }
                            if (!native.Animations.TryGetValue(clip, out double duration) || !local.Animations.ContainsKey(clip))
                            {
                                Record(m + 1, clipNumber, "missing-clip");
                                continue;
                            }
                            Ink[] a = new Ink[Samples], b = new Ink[Samples];
                            int different = 0;
                            for (int i = 0; i < Samples; i++)
                            {
                                double seconds = duration * i / Samples;
                                a[i] = Paint(local, clip, seconds);
                                b[i] = Paint(native, clip, seconds);
                                if (Significant(a[i], b[i])) different++;
                            }
                            string status = a.Concat(b).Any(f => f.Area == 0) ? "blank" :
                                different >= Samples / 2 ? "size" : different > 0 ? "transient" :
                                a.Concat(b).Any(f => f.Edge) ? "edge" : "ok";
                            Record(m + 1, clipNumber, status, $"{different},{Summary(a)},{Summary(b)}");
                        }
                    }
                    catch (Exception ex) { Error(m + 1, ex); }
                }
            }
            catch (Exception ex) { Error(0, ex); }
        });
        Console.WriteLine("Category,ID,Model,Clip,Status,DifferentFrames,LocalW,LocalH,LocalPixels,LocalEdges,LocalBlank,NativeW,NativeH,NativePixels,NativeEdges,NativeBlank");
        foreach (var row in rows.OrderBy(r => r.Key, StringComparer.Ordinal)) Console.WriteLine(row.Csv);
        Console.Error.WriteLine($"{entries.Length} entries, {Samples} poses per clip. " +
            string.Join(", ", rows.GroupBy(r => r.Status).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")));
        return rows.Any(r => r.Status is not ("ok" or "native-only")) ? 1 : 0;
    }
}
