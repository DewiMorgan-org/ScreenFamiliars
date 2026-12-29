using System.IO;
using System.Windows;
using System.Windows.Media;
using J = System.Text.Json.JsonElement;
using static System.Math;

namespace ScreenFamiliars;

sealed partial class SpineBones
{
    readonly J[] setup;
    readonly int[] parent;
    readonly Matrix[] local;
    internal readonly Matrix[] World;
    readonly Dictionary<string, int> indices = new();
    internal int Id(string name) => indices.TryGetValue(name, out int i) ? i : throw new InvalidDataException($"Missing bone {name}.");
    internal SpineBones(J root)
    {
        setup = root.Field("bones").Items().ToArray();
        if (setup.Length is < 1 or > 1024) throw new InvalidDataException("Skeleton exceeds viewer limits.");
        parent = new int[setup.Length]; local = new Matrix[setup.Length]; World = new Matrix[setup.Length];
        for (int i = 0; i < setup.Length; i++)
        {
            var b = setup[i];
            parent[i] = b.Str("parent") == "" ? -1 : Id(b.Str("parent"));
            indices.Add(b.Str("name"), i);
        }
        constraints = Constraints(root);
        if (constraints.Length > 64) throw new InvalidDataException("Too many constraints.");
    }
    internal static Matrix Basis(double x, double y, double angle, double sx, double sy, double shearX = 0, double shearY = 0)
    {
        double a = (angle + shearX) * PI / 180, b = (angle + 90 + shearY) * PI / 180;
        return new(Cos(a) * sx, Sin(a) * sx, Cos(b) * sy, Sin(b) * sy, x, y);
    }
    internal void Pose(J animation, double seconds)
    {
        J tracks = animation.Field("bones");
        for (int i = 0; i < setup.Length; i++)
        {
            J b = setup[i], keys = tracks.Field(b.Str("name"));
            SpanKeys Track(string name) => SpanKeys.At(keys.Field(name), seconds);
            var move = Track("translate"); var scale = Track("scale"); var shear = Track("shear");
            local[i] = Basis(b.Num("x") + move.Value("x"), b.Num("y") + move.Value("y", 1),
                b.Num("rotation") + Track("rotate").Value(), b.Num("scaleX", 1) * scale.Value("x", 0, 1),
                b.Num("scaleY", 1) * scale.Value("y", 1, 1), b.Num("shearX") + shear.Value("x"), b.Num("shearY") + shear.Value("y", 1));
            Update(i);
        }
        foreach (var rule in constraints) rule.Apply(animation, seconds);
    }
    void Update(int i)
    {
        Matrix m = local[i];
        if (parent[i] >= 0)
        {
            var basis = World[parent[i]];
            var pos = basis.Transform(new Point(m.OffsetX, m.OffsetY));
            switch (setup[i].Str("inherit", setup[i].Str("transform")))
            {
                case "onlyTranslation": basis = Matrix.Identity; break;
                case "noRotationOrReflection":
                    basis = new Matrix(new Vector(basis.M11, basis.M12).Length, 0, 0, new Vector(basis.M21, basis.M22).Length, 0, 0); break;
                case "noScale": case "noScaleOrReflection": basis = Basis(0, 0, Atan2(basis.M12, basis.M11) * 180 / PI, 1, 1); break;
            }
            m *= basis; m.OffsetX = pos.X; m.OffsetY = pos.Y;
        }
        World[i] = m;
    }
    Point Origin(int i) => World[i].Transform(new Point());
    void Turn(int i, double angle, double mix, double stretch = 1)
    {
        Matrix w = World[i];
        double delta = IEEERemainder(angle - Atan2(w.M12, w.M11), Tau) * mix;
        w.M11 *= stretch; w.M12 *= stretch;
        w.RotateAt(delta * 180 / PI, w.OffsetX, w.OffsetY);
        SetWorld(i, w);
    }
    void SetWorld(int i, Matrix w)
    {
        World[i] = w;
        // Only descendants inherit the correction. Keep independent IK chains intact.
        Span<bool> touched = stackalloc bool[World.Length];
        touched.Clear(); touched[i] = true;
        for (int k = i + 1; k < World.Length; k++)
            if (parent[k] >= 0 && touched[parent[k]]) { Update(k); touched[k] = true; }
    }
    void Aim(J rule)
    {
        int[] chain = rule.Field("bones").Items().Select(b => Id(b.GetString()!)).ToArray();
        if (chain.Length is < 1 or > 2) return;
        int a = chain[0], b = chain[^1];
        Point goal = Origin(Id(rule.Str("target")));
        Vector dir = goal - Origin(a);
        double target = Atan2(dir.Y, dir.X), dist = dir.Length, mix = rule.Num("mix", 1);
        if (dist < 1e-5 || mix == 0) return;
        double first = (Origin(b) - Origin(a)).Length;
        double last = World[b].Transform(new Vector(setup[b].Num("length"), 0)).Length;
        double span = first + last;
        bool rescale = rule.Field(dist > span ? "stretch" : "compress").ValueKind == System.Text.Json.JsonValueKind.True;
        double stretch = rescale && span > .001 ? 1 + mix * (dist / span - 1) : 1;
        if (chain.Length == 1 || first < .0001) { Turn(b, target, mix, stretch); return; }
        double bend = rule.Field("bendPositive").ValueKind == System.Text.Json.JsonValueKind.False ? -1 : 1;
        // A reflected parent reverses the joint's bend in world space.
        if (parent[a] >= 0 && World[parent[a]].Determinant < 0) bend = -bend;
        double offset = Acos(Clamp((first * first + dist * dist - last * last) / (2 * first * dist), -1, 1));
        Vector link = Origin(b) - Origin(a);
        double jointBias = Atan2(link.Y, link.X) - Atan2(World[a].M12, World[a].M11);
        Turn(a, target - bend * offset - jointBias, mix, stretch);
        Vector remaining = goal - Origin(b);
        Turn(b, Atan2(remaining.Y, remaining.X), mix);
    }
}
