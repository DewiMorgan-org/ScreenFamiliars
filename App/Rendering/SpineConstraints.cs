using System.Windows;
using System.Windows.Media;
using J = System.Text.Json.JsonElement;
using Kind = System.Text.Json.JsonValueKind;
using static System.Math;

namespace ScreenFamiliars;

sealed partial class SpineBones
{
    readonly record struct Constraint(double Order, Action<J, double> Apply);
    readonly Constraint[] constraints;
    internal readonly List<string> Warnings = new();

    Constraint[] Constraints(J root)
    {
        var result = new List<Constraint>();
        foreach (var rule in root.Field("ik").Items())
            result.Add(new(rule.Num("order"), (_, _) => Aim(rule)));
        foreach (var rule in root.Field("transform").Items())
        {
            if (rule.Field("relative").ValueKind == Kind.True || rule.Field("local").ValueKind == Kind.True)
            { Warnings.Add("relative/local transform"); continue; }
            result.Add(new(rule.Num("order"), (_, _) => Follow(rule)));
        }
        foreach (var rule in root.Field("path").Items())
        {
            // Unweighted cubic paths. Open paths have an extra pair of end handles.
            var slot = root.Field("slots").Items().FirstOrDefault(s => s.Str("name") == rule.Str("target"));
            var skin = root.Field("skins").Items().FirstOrDefault(s => s.Str("name") == "default");
            var shape = skin.Field("attachments").Field(rule.Str("target")).Field(slot.Str("attachment"));
            var vertices = shape.Field("vertices").Items().Select(SpineFields.Number).ToArray();
            var ends = shape.Field("lengths").Items().Select(SpineFields.Number).ToArray();
            bool closed = shape.Field("closed").ValueKind == Kind.True;
            int segments = ends.Length - (closed ? 0 : 1);
            var chain = rule.Field("bones").Items().Select(j => Id(j.GetString()!)).ToArray();
            var mode = rule.Str("rotateMode", "tangent");
            if (vertices.Length != shape.Num("vertexCount") * 2 ||
                segments < 1 || vertices.Length != ends.Length * 6 || ends.Length > 1024 ||
                mode is not ("chain" or "tangent") || chain.Length is < 1 or > 128 ||
                rule.Str("positionMode", "percent") != "percent" || rule.Str("spacingMode", "length") != "length")
            { Warnings.Add("complex path"); continue; }
            int driver = Id(slot.Str("bone"));
            bool constant = shape.Field("constantSpeed").ValueKind != Kind.False;
            var distances = new double[segments * 16];
            var spacing = new double[chain.Length];
            result.Add(new(rule.Num("order"), (animation, time) =>
            {
                var keys = animation.Field("path").Field(rule.Str("name")).Field("position");
                double t = rule.Num("position") + SpanKeys.At(keys, time).Value();

                Point At(int segment, int k)
                {
                    int p = (segment * 6 + 2 * k) % vertices.Length;
                    return World[driver].Transform(new Point(vertices[p], vertices[p + 1]));
                }
                Point Position(int segment, double u, out Vector tangent)
                {
                    double v = 1 - u;
                    Point a = At(segment, 1), b = At(segment, 2), c = At(segment, 3), d = At(segment, 4);
                    tangent = v * v * (b - a) + 2 * v * u * (c - b) + u * u * (d - c);
                    return a + 3 * v * v * u * (b - a) + 3 * v * u * u * (c - a) + u * u * u * (d - a);
                }
                // Constant-speed paths measure distance in world space. Invert
                // that arc length before evaluating the exact cubic and tangent.
                if (constant)
                {
                    Point previous = At(0, 1);
                    double length = 0;
                    for (int j = 0; j < distances.Length; j++)
                    {
                        var next = Position(j / 16, (j % 16 + 1) / 16d, out _);
                        length += (next - previous).Length;
                        distances[j] = length;
                        previous = next;
                    }
                }
                var lengths = constant ? distances : ends;
                int steps = constant ? 16 : 1;
                double total = lengths[segments * steps - 1];
                if (total <= 1e-9) return;
                Point Sample(double distance, out Vector tangent)
                {
                    if (closed) distance -= Floor(distance / total) * total;
                    if (distance < 0 || distance > total)
                    {
                        // Open paths continue along the end tangent.
                        bool after = distance > total;
                        var edge = Position(after ? segments - 1 : 0, after ? 1 : 0, out tangent);
                        if (tangent.LengthSquared < 1e-12) return edge;
                        tangent.Normalize();
                        return edge + tangent * (after ? distance - total : distance);
                    }
                    int index = 0;
                    while (index < segments * steps - 1 && distance > lengths[index]) index++;
                    double start = index == 0 ? 0 : lengths[index - 1];
                    double f = (distance - start) / Max(1e-9, lengths[index] - start);
                    return Position(index / steps, (index % steps + f) / steps, out tangent);
                }
                double space = rule.Num("spacing"), mix = rule.Num("mixRotate", 1);
                double offset = rule.Num("rotation") * CopySign(PI / 180, World[driver].Determinant);
                for (int i = 0; i < chain.Length; i++)
                {
                    var basis = World[chain[i]];
                    spacing[i] = (setup[chain[i]].Num("length") + space) * new Vector(basis.M11, basis.M12).Length;
                }
                double distance = t * total;
                var pos = Sample(distance, out var tangent);
                for (int i = 0; i < chain.Length; i++)
                {
                    int id = chain[i];
                    var w = World[id];
                    w.OffsetX += (pos.X - w.OffsetX) * rule.Num("mixX", 1);
                    w.OffsetY += (pos.Y - w.OffsetY) * rule.Num("mixY", rule.Num("mixX", 1));
                    distance += spacing[i];
                    var next = Sample(distance, out var nextTangent);
                    Vector direction = mode == "chain" && spacing[i] > 0 ? next - pos : tangent;
                    if (mix != 0 && direction.LengthSquared > 1e-12)
                    {
                        double delta = Atan2(direction.Y, direction.X) + offset - Atan2(w.M12, w.M11);
                        w.RotateAt(IEEERemainder(delta, Tau) * mix * 180 / PI, w.OffsetX, w.OffsetY);
                        if (mode == "chain" && offset == 0)
                            next += (w.Transform(new Vector(setup[id].Num("length"), 0)) - direction) * mix;
                    }
                    SetWorld(id, w);
                    pos = next;
                    tangent = nextTangent;
                }
            }));
        }
        return result.OrderBy(c => c.Order).ToArray();
    }

    // World-space absolute constraints. Resolve both axes from the same
    // sample so partial rotation and shear mixes remain independent.
    void Follow(J rule)
    {
        var target = World[Id(rule.Str("target"))];
        var pos = target.Transform(new Point(rule.Num("x"), rule.Num("y")));
        double tx = Atan2(target.M12, target.M11), ty = Atan2(target.M22, target.M21);
        double radians = CopySign(PI / 180, target.Determinant);
        foreach (var joint in rule.Field("bones").Items())
        {
            int id = Id(joint.GetString()!);
            var w = World[id];
            double x = Atan2(w.M12, w.M11), y = Atan2(w.M22, w.M21);
            double rotate = IEEERemainder(tx - x + rule.Num("rotation") * radians, Tau) * rule.Num("mixRotate", 1);
            double shear = IEEERemainder(ty - tx - y + x + rule.Num("shearY") * radians, Tau) * rule.Num("mixShearY", 1);
            double sx = new Vector(w.M11, w.M12).Length, sy = new Vector(w.M21, w.M22).Length;
            sx += (new Vector(target.M11, target.M12).Length + rule.Num("scaleX") - sx) * rule.Num("mixScaleX", 1);
            sy += (new Vector(target.M21, target.M22).Length + rule.Num("scaleY") - sy) * rule.Num("mixScaleY", rule.Num("mixScaleX", 1));
            w.OffsetX += (pos.X - w.OffsetX) * rule.Num("mixX", 1);
            w.OffsetY += (pos.Y - w.OffsetY) * rule.Num("mixY", rule.Num("mixX", 1));
            w.M11 = sx * Cos(x + rotate); w.M12 = sx * Sin(x + rotate);
            w.M21 = sy * Cos(y + rotate + shear); w.M22 = sy * Sin(y + rotate + shear);
            SetWorld(id, w);
        }
    }
}
