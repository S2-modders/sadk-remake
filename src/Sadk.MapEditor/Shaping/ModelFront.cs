using System.Numerics;
using Core.Game.Map;
using Core.MapEditor.Objects;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Formats.Gltf;

namespace Core.MapEditor.Shaping;

/// <summary>
/// Which way a model faces in itself (docs/remake/map-editor.md §3.4), read off its mesh: a model put down with direction 0
/// (<see cref="MapDirections"/>) faces the way of its front, one with direction <c>d</c> the way <c>d + front</c>. The original's
/// models have no such value, and their artists faced them differently (the fingerpost's "E" points to 80°, the bears' cave opens
/// to 158°), so a part turned over needs it: what is mirrored is the way the model faces, not its direction (<see cref="DirectionTurn.Of(int?, double)"/>).
/// </summary>
[ModApi(Since = "0.4.1")]
public static class ModelFront
{
    // the model seen from above as the share of its surface in rings, layers and degrees
    const int Rings = 6, Layers = 6, Degrees = 360;

    // the surface is spread over so many points, and each over some degrees beside it, so a mesh of few large triangles compares too
    const int Points = 20000, Spread = 18;
    const double SpreadWidth = 6;

    /// <summary>
    /// The front of a model in degrees clockwise from above, from 0 to 360: the axis through its origin (it is turned about it, and
    /// stands on its place with it) across which the model, turned over, covers itself best, and of its two ends the one with more
    /// of the surface. 0 for a model without a drawn surface off its origin. A model without a clear axis (a round tree) gets the
    /// best of many alike.
    /// </summary>
    public static double Of(SadkModel model)
    {
        var triangles = new List<(Vector3 A, Vector3 B, Vector3 C, double Area)>();
        double area = 0;
        foreach (var mesh in model.Meshes)
            foreach (var p in mesh.Primitives)
            {
                if (p.Material is null) continue;
                for (int i = 0; i + 2 < p.Indices.Length; i += 3)
                {
                    var (a, b, c) = (mesh.Positions[p.Indices[i]], mesh.Positions[p.Indices[i + 1]], mesh.Positions[p.Indices[i + 2]]);
                    double s = Vector3.Cross(b - a, c - a).Length() / 2.0;
                    if (!(s > 0)) continue;
                    triangles.Add((a, b, c, s));
                    area += s;
                }
            }
        if (triangles.Count == 0) return 0;

        // points spread evenly over the surface: each triangle its share, over its area by an additive sequence (the plastic number's)
        var points = new List<(double Angle, double Radius, float Y, double Weight)>();
        double x = 0, z = 0, far = 0;
        float low = float.MaxValue, high = float.MinValue;
        foreach (var (a, b, c, s) in triangles)
        {
            int n = Math.Max(1, (int)Math.Round(Points * s / area));
            for (int k = 1; k <= n; k++)
            {
                double u = k * 0.7548776662466927 % 1, v = k * 0.5698402909980532 % 1;
                if (u + v > 1) (u, v) = (1 - u, 1 - v);
                var at = a + (b - a) * (float)u + (c - a) * (float)v;
                // the map's directions: 0 towards higher rows (Godot's -z), 90 along the columns (x)
                double radius = Math.Sqrt(at.X * (double)at.X + at.Z * (double)at.Z), w = s / n;
                points.Add((Math.Atan2(at.X, -at.Z) * 180 / Math.PI, radius, at.Y, w));
                x += at.X * w;
                z += -at.Z * w;
                far = Math.Max(far, radius);
                low = Math.Min(low, at.Y);
                high = Math.Max(high, at.Y);
            }
        }
        if (!(far > 0)) return 0;
        double height = high > low ? high - low : 1;
        var share = new double[Layers * Rings, Degrees];
        foreach (var (angle, radius, y, w) in points)
        {
            int layer = Math.Min(Layers - 1, (int)((y - low) / height * Layers)), ring = Math.Min(Rings - 1, (int)(radius / far * Rings));
            // a point far from the origin says more about a direction than one near it
            share[layer * Rings + ring, Wrap((int)Math.Floor(angle))] += w * radius;
        }
        share = Blurred(share);

        // how much of the model covers itself when turned over about an axis: bin i goes to sum − 1 − i, the axis lies at sum / 2 degrees
        var covers = new double[Degrees];
        for (int sum = 0; sum < Degrees; sum++)
            for (int r = 0; r < Layers * Rings; r++)
                for (int i = 0; i < Degrees; i++) covers[sum] += Math.Min(share[r, i], share[r, Wrap(sum - 1 - i)]);
        int best = 0;
        for (int sum = 1; sum < Degrees; sum++)
            if (covers[sum] > covers[best]) best = sum;
        double axis = (best + Peak(covers[Wrap(best - 1)], covers[best], covers[Wrap(best + 1)])) / 2;
        double rad = axis * Math.PI / 180;
        if (x * Math.Sin(rad) + z * Math.Cos(rad) < 0) axis += 180;
        return (axis % 360 + 360) % 360;
    }

    static int Wrap(int degrees) => (degrees % Degrees + Degrees) % Degrees;

    // where between three neighbouring values the highest lies (the parabola through them)
    static double Peak(double before, double at, double after) =>
        before - 2 * at + after is var bend && bend < 0 ? Math.Clamp((before - after) / (2 * bend), -0.5, 0.5) : 0;

    static double[,] Blurred(double[,] share)
    {
        var to = new double[share.GetLength(0), Degrees];
        for (int k = -Spread; k <= Spread; k++)
        {
            double w = Math.Exp(-0.5 * (k / SpreadWidth) * (k / SpreadWidth));
            for (int r = 0; r < share.GetLength(0); r++)
                for (int i = 0; i < Degrees; i++) to[r, Wrap(i + k)] += w * share[r, i];
        }
        return to;
    }
}

/// <summary>
/// How the types of a map's objects stand and face (docs/remake/map-editor.md §3.4), for a paste that turns or mirrors them
/// (<see cref="PasteOptions.Fronts"/>, <see cref="Objects.CopyPaste.Turned"/>): the way every object of a type stands when the map
/// gives it none, the front of its model (<see cref="ModelFront"/>), and the family of types that stand for each other's turns
/// (<see cref="ObjectData.FamilyOf"/>: the eight fingerposts), which a map that keeps no directions turns by. Each answer is kept.
/// <code><![CDATA[
/// // which way a copy of a type's object stands that the map gives no direction, mirrored from left to right
/// int? direction = new DirectionTurn(Mirrored: true, Degrees: 0).Of(c.Fronts.StandingOf(type), c.Fronts.FrontOf(type));
/// ]]></code>
/// </summary>
/// <param name="rot">the range a type's yaw is drawn from in degrees (<c>rot</c> of its element in <c>map_objects.xml</c>; 0 and 0 without
/// one), or null for a type that is no landscape element (an animal)</param>
/// <param name="model">a type's model, or null for one without or one that cannot be read</param>
/// <param name="data">the families, and the fronts no mesh tells</param>
[ModApi(Since = "0.4.1")]
public sealed class ModelFronts(Func<RegistryEntry, (int From, int To)?> rot, Func<RegistryEntry, SadkModel?> model, ObjectData data)
{
    readonly Dictionary<RegistryEntry, double> fronts = new();
    readonly Dictionary<IReadOnlyList<string>, Dictionary<RegistryEntry, double>> families = new();

    /// <summary>
    /// The direction every object of a type stands in when the map gives it none: its element's <c>rot</c>, when the range is one
    /// value (none given: 0; <c>MapObjLayer::AddInstance</c> S 0068dd40 draws the yaw from the range). Null for a type turned at
    /// random and for one that is no landscape element.
    /// </summary>
    public int? StandingOf(RegistryEntry type) =>
        rot(type) is { } r && r.From == r.To ? MapDirections.Wrap(r.From) : null;

    /// <summary>
    /// The front the data gives a type (<see cref="ObjectData.FrontOf"/>), else its model's (<see cref="ModelFront.Of"/>); 0 for a type
    /// without either (an animal faces its direction).
    /// </summary>
    public double FrontOf(RegistryEntry type)
    {
        if (data.FrontOf(type.Kind.Name, type.Key) is { } given) return given;
        if (fronts.TryGetValue(type, out double known)) return known;
        return fronts[type] = model(type) is { } m ? ModelFront.Of(m) : 0;
    }

    /// <summary>
    /// The type that faces the way a type does after a turn, for a map that keeps no directions: of its family, the one that faces
    /// most nearly that way; the type itself without a family or for a turn that keeps the directions.
    /// <para>
    /// The ways of a family's types are taken without what their models have in common: the eight fingerposts' arms all lie some 10°
    /// beside the compass point they stand for, and turned over they would lie as far beside it on the other side, where the
    /// neighbouring post is nearly as close.
    /// </para>
    /// </summary>
    public RegistryEntry Facing(RegistryEntry type, DirectionTurn turn)
    {
        if (turn == DirectionTurn.None || data.FamilyOf(type.Kind.Name, type.Key) is not { } keys) return type;
        if (!families.TryGetValue(keys, out var ways)) families[keys] = ways = Ways(type, keys);
        if (!ways.TryGetValue(type, out double way)) return type;
        double wanted = (turn.Mirrored ? -way : way) + turn.Degrees;
        return ways.OrderBy(w => Math.Round(Apart(w.Value, wanted), 6)).ThenBy(w => w.Key == type ? 0 : 1).First().Key;
    }

    // each type of a family that always stands the same way, with the way it faces less the family's common part: how far on average
    // the ways lie beside the even steps their number makes
    Dictionary<RegistryEntry, double> Ways(RegistryEntry of, IReadOnlyList<string> keys)
    {
        var ways = new Dictionary<RegistryEntry, double>();
        foreach (string key in keys)
            if (of.Kind.Entries.FirstOrDefault(e => e.Key == key) is { } type && StandingOf(type) is { } standing) ways[type] = standing + FrontOf(type);
        if (ways.Count < 2) return ways;
        double sin = 0, cos = 0;
        foreach (double way in ways.Values)
        {
            double a = way * ways.Count * Math.PI / 180;
            sin += Math.Sin(a);
            cos += Math.Cos(a);
        }
        double beside = Math.Atan2(sin, cos) * 180 / Math.PI / ways.Count;
        foreach (var type in ways.Keys.ToList()) ways[type] -= beside;
        return ways;
    }

    static double Apart(double a, double b) => Math.Abs(Math.IEEERemainder(a - b, 360));
}
