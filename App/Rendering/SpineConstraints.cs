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
            // Single point on a closed, unweighted Bezier loop.
            var slot = root.Field("slots").Items().FirstOrDefault(s => s.Str("name") == rule.Str("target"));
            var skin = root.Field("skins").Items().FirstOrDefault(s => s.Str("name") == "default");
            var shape = skin.Field("attachments").Field(rule.Str("target")).Field(slot.Str("attachment"));
            var vertices = shape.Field("vertices").Items().Select(SpineFields.Number).ToArray();
            var ends = shape.Field("lengths").Items().Select(SpineFields.Number).ToArray();
            if (shape.Field("closed").ValueKind != Kind.True || vertices.Length != shape.Num("vertexCount") * 2 ||
                ends.Length == 0 || vertices.Length != ends.Length * 6 || rule.Num("mixRotate", 1) != 0 ||
                rule.Field("bones").Items().Count() != 1 || rule.Str("positionMode", "percent") != "percent")
            { Warnings.Add("complex path"); continue; }
            result.Add(new(rule.Num("order"), (animation, time) =>
            {
                var keys = animation.Field("path").Field(rule.Str("name")).Field("position");
                double t = rule.Num("position") + SpanKeys.At(keys, time).Value();
                double distance = (t - Floor(t)) * ends[^1];
                int segment = 0;
                while (segment < ends.Length - 1 && distance > ends[segment]) segment++;
                double start = segment == 0 ? 0 : ends[segment - 1];
                double u = (distance - start) / Max(.00001, ends[segment] - start), v = 1 - u;
                Point At(int k)
                {
                    int p = (segment * 6 + 2 * k) % vertices.Length;
                    return World[Id(slot.Str("bone"))].Transform(new Point(vertices[p], vertices[p + 1]));
                }
                Point a = At(1), b = At(2), c = At(3), d = At(4);
                Point pos = a + 3 * v * v * u * (b - a) + 3 * v * u * u * (c - a) + u * u * u * (d - a);
                int id = Id(rule.Field("bones")[0].GetString()!);
                var w = World[id];
                w.OffsetX += (pos.X - w.OffsetX) * rule.Num("mixX", 1);
                w.OffsetY += (pos.Y - w.OffsetY) * rule.Num("mixY", rule.Num("mixX", 1));
                SetWorld(id, w);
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
