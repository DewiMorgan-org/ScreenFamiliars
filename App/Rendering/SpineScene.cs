using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using J = System.Text.Json.JsonElement;
using static System.Math;

namespace ScreenFamiliars;

sealed class SpinePart
{
    readonly record struct Weight(int Bone, Point Offset, double Amount);
    readonly Weight[][] vertices;
    readonly int[] triangles;
    readonly Point[] uv, points;
    readonly Texture page;
    readonly Color tint;
    readonly int components;
    internal bool Mesh { get; }

    internal SpinePart(J art, AtlasPart region, int bone, int boneCount)
    {
        page = region.Page; tint = art.Tint(); Mesh = art.Str("type") == "mesh";
        if (Mesh)
        {
            var tex = art.Field("uvs").EnumerateArray().Select(SpineFields.Number).ToArray();
            if (tex.Length is < 6 or > 65536 || tex.Length % 2 != 0) throw new InvalidDataException("Invalid UV count.");
            uv = new Point[tex.Length / 2]; vertices = new Weight[uv.Length][];
            var data = art.Field("vertices").EnumerateArray().Select(SpineFields.Number).ToArray();
            bool weighted = data.Length != tex.Length;
            int at = 0;
            for (int i = 0; i < uv.Length; i++)
            {
                uv[i] = region.Pixel(tex[2 * i], tex[2 * i + 1]);
                int count = weighted ? (int)data[at++] : 1;
                if (count is < 1 or > 128) throw new InvalidDataException("Invalid weight count.");
                vertices[i] = new Weight[count];
                components += count * 2;
                for (int k = 0; k < count; k++)
                {
                    int joint = weighted ? (int)data[at++] : bone;
                    if ((uint)joint >= boneCount) throw new InvalidDataException("Invalid bone index.");
                    vertices[i][k] = new(joint, new(data[at++], data[at++]), weighted ? data[at++] : 1);
                }
            }
            triangles = art.Field("triangles").EnumerateArray().Select(x => x.GetInt32()).ToArray();
            if (at != data.Length || triangles.Length % 3 != 0 || triangles.Any(i => i < 0 || i >= uv.Length))
                throw new InvalidDataException("Invalid triangle or vertex data.");
        }
        else
        {
            var local = SpineBones.Basis(art.Num("x"), art.Num("y"), art.Num("rotation"), art.Num("scaleX", 1), art.Num("scaleY", 1));
            double w = art.Num("width", region.FullW), h = art.Num("height", region.FullH);
            double x = w * (region.Left / (double)region.FullW - .5), y = h * (region.Bottom / (double)region.FullH - .5);
            double r = x + w * region.W / region.FullW, t = y + h * region.H / region.FullH;
            Point[] corners = [new(x, t), new(r, t), new(x, y), new(r, y)];
            vertices = corners.Select(p => new Weight[] { new(bone, local.Transform(p), 1) }).ToArray();
            uv = corners.Select(p => region.Pixel(.5 + p.X / w, .5 - p.Y / h)).ToArray();
            triangles = [0, 1, 2, 2, 1, 3];
        }
        points = new Point[uv.Length];
    }
    internal void Pose(Matrix[] world, Matrix camera, SpanKeys deform)
    {
        var shifts = deform.Deform(components);
        int index = 0;
        for (int i = 0; i < vertices.Length; i++)
        {
            double x = 0, y = 0;
            foreach (var weight in vertices[i])
            {
                var pos = weight.Offset;
                if (shifts != null) { pos.X += shifts[index++]; pos.Y += shifts[index++]; }
                Point p = world[weight.Bone].Transform(pos);
                x += p.X * weight.Amount; y += p.Y * weight.Amount;
            }
            points[i] = camera.Transform(new Point(x, y));
        }
    }

    internal void Include(ref Rect bounds)
    {
        foreach (var point in points) bounds.Union(point);
    }

    internal void Draw(TextureMesh buffer, Color slot)
    {
        var color = Color.FromArgb((byte)(slot.A * tint.A / 255), (byte)(slot.R * tint.R / 255), (byte)(slot.G * tint.G / 255), (byte)(slot.B * tint.B / 255));
        for (int i = 0; i < triangles.Length; i += 3)
        {
            int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            buffer.Triangle(page, points[a], points[b], points[c], uv[a], uv[b], uv[c], color);
        }
    }
}

sealed partial class SpineScene
{
    readonly SpineBones bones;
    readonly J[] slots;
    readonly Dictionary<(string Slot, string Name), SpinePart> parts = new();
    TextureMesh buffer;
    readonly Dictionary<string, Rect> frames = new();
    double detail = 1;
    internal int PixelWidth => (int)Ceiling(Width * detail);
    internal int PixelHeight => (int)Ceiling(Height * detail);
    internal void SetDetail(double next)
    {
        if (next == detail) return;
        detail = next;
        buffer = new(PixelWidth, PixelHeight);
    }
    internal readonly Dictionary<string, (J Keys, double Duration)> Clips = new();
    internal readonly string Info;
    internal readonly int Width, Height;
    internal int Visible { get; private set; }
    internal byte[] Pixels => buffer.Pixels;
    internal SpineScene(string json, SpineAtlas atlas)
    {
        using var document = JsonDocument.Parse(json);
        J root = document.RootElement.Clone(), header = root.Field("skeleton");
        string version = header.Str("spine");
        if (!version.StartsWith("4.")) throw new InvalidDataException("Choose a Spine 4 JSON export.");
        bones = new(root);
        slots = root.Field("slots").Items().ToArray();
        if (slots.Length > 1024) throw new InvalidDataException("Too many slots.");
        var skin = root.Field("skins").Items().FirstOrDefault(s => s.Str("name") == "default").Field("attachments");
        if (skin.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Include a default skin.");
        int skipped = 0;
        foreach (J slot in slots)
        {
            string name = slot.Str("name");
            J objects = skin.Field(name);
            if (objects.ValueKind != JsonValueKind.Object) continue;
            foreach (var entry in objects.EnumerateObject())
            {
                var art = entry.Value;
                if (art.Str("type") == "path") continue;
                if (art.Str("type", "region") is not ("mesh" or "region")) { skipped++; continue; }
                string path = art.Str("path", art.Str("name", entry.Name));
                if (!atlas.TryGetValue(path, out var region)) throw new InvalidDataException($"Region '{path}' is missing. Check the atlas.");
                parts.Add((name, entry.Name), new(art, region, bones.Id(slot.Str("bone")), bones.World.Length));
            }
        }
        if (parts.Count == 0) throw new InvalidDataException("No supported attachments.");
        if (root.Field("animations").ValueKind == JsonValueKind.Object)
            foreach (var clip in root.Field("animations").EnumerateObject())
                Clips.Add(clip.Name, (clip.Value, Max(.01, SpineFields.Duration(clip.Value))));
        if (Clips.Count == 0) Clips.Add("Setup", (default, 1));
        var initial = Measure(Clips.Keys.FirstOrDefault(k => k.Contains("idle", StringComparison.OrdinalIgnoreCase)) ?? Clips.Keys.First());
        double ratio = 480 / Max(initial.Width, initial.Height);
        Width = 24 + (int)Ceiling(initial.Width * ratio);
        Height = 24 + (int)Ceiling(initial.Height * ratio);
        buffer = new(Width, Height);
        var warnings = bones.Warnings;
        foreach (string field in new[] { "physics" })
            if (root.Field(field).Items().Any()) warnings.Add(field);
        if (skipped > 0) warnings.Add($"{skipped} special attachments");
        if (Clips.Values.Any(c => c.Keys.Field("drawOrder").Items().Any())) warnings.Add("draw order");
        if (slots.Any(s => s.Str("blend", "normal") != "normal")) warnings.Add("blend modes");
        Info = $"Spine {version}  ·  {bones.World.Length} bones  ·  {parts.Count} parts  ·  {parts.Values.Count(p => p.Mesh)} meshes" +
            (warnings.Count > 0 ? "  ·  Skipped " + string.Join(", ", warnings) : "");
    }

    internal BitmapSource Render(string clip, double seconds)
    {
        Draw(clip, seconds);
        return buffer.Finish();
    }

    // Match the native player's fixed per-clip framing. Exported setup
    // dimensions can be empty or include large amounts of unused space.
    Rect Measure(string clip)
    {
        if (frames.TryGetValue(clip, out var cached)) return cached;
        var bounds = Rect.Empty;
        for (int i = 0; i < 16; i++)
            Pose(clip, Clips[clip].Duration * i / 16, Matrix.Identity, true, ref bounds);
        if (bounds.Width <= 0 || bounds.Height <= 0 ||
            !double.IsFinite(bounds.X + bounds.Y + bounds.Width + bounds.Height))
            throw new InvalidDataException("No visible animation bounds.");
        return frames[clip] = bounds;
    }

    internal void Draw(string clip, double seconds)
    {
        var box = Measure(clip);
        double scale = Min((Width - 24) / box.Width, (Height - 24) / box.Height);
        double x = Width * .5 - (box.X + box.Width * .5) * scale;
        double y = Height * .5 + (box.Y + box.Height * .5) * scale;
        var camera = new Matrix(scale * detail, 0, 0, -scale * detail, x * detail, y * detail);
        buffer.Begin();
        Pose(clip, seconds, camera, false, ref box);
    }

    void Pose(string clip, double seconds, Matrix camera, bool measuring, ref Rect bounds)
    {
        var keys = Clips[clip].Keys;
        bones.Pose(keys, seconds);
        Visible = 0;
        var deform = keys.Field("attachments").Field("default");
        foreach (J slot in slots)
        {
            string name = slot.Str("name");
            var track = keys.Field("slots").Field(name);
            var swap = SpanKeys.At(track.Field("attachment"), seconds);
            string id = swap.Active ? swap.From.Str("name") : slot.Str("attachment");
            if (!parts.TryGetValue((name, id), out var part)) continue;
            var tint = SpanKeys.At(track.Field("rgba"), seconds).Rgba(slot.Tint());
            if (!measuring && tint.A == 0) continue;
            part.Pose(bones.World, camera, SpanKeys.At(deform.Field(name).Field(id).Field("deform"), seconds));
            if (measuring) part.Include(ref bounds);
            else part.Draw(buffer, tint);
            Visible++;
        }
    }
}
