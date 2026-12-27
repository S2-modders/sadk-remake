using System.Xml.Linq;
using Core.Game.Rendering.Particles;
using Core.Game.Rendering.Projectiles;
using Godot;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The projectiles as they are drawn, without a scene tree (docs/remake/renderer.md §16.3; <c>S2CG::ProjectileTable</c> and
/// <c>S2CG::Projectile</c>): the looks by type over the installation's file and a mod's own, the arc, the turn along it, the
/// tumbling and the point aimed at.
/// </summary>
public sealed class ProjectileTests
{
    static readonly string Document = Path.Combine(TestPaths.Repository, "src/Base/core.game/assets/visuals/projectiles.xml");

    static XDocument? Records =>
        MatchKit.Conversion is { } c && Path.Combine(c, "data", ProjectileLooks.RecordsPath) is var p && File.Exists(p) ? XDocument.Load(p) : null;

    // ── the looks ─────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TheProjectileTypesTakeTheirRecordsInTheOriginalsSlotOrder()
    {
        if (Records is not { } records) return;
        var looks = ProjectileLooks.Parse(XDocument.Load(Document), records);
        Assert.Empty(looks.Problems);
        // AddProjectile S 006a3d90: 0 → record 1, 1 → record 0, 2 → record 3, 3 → record 2
        Assert.Equal(new[] { "Arrow", "CatapultStone", "Bolt", "SlingStone" }, Enumerable.Range(0, 4).Select(t => looks.Of(t)!.Name));
        Assert.Equal(new[] { "go_bowarrow", "go_catatpultammo", "go_crossbowbolt", "go_slingshotstone" },
            Enumerable.Range(0, 4).Select(t => Path.GetFileNameWithoutExtension(looks.Of(t)!.Mesh!.Replace('\\', '/')).ToLowerInvariant()));
        // the gravities of ComputeLaunchVelocity S 006a32b0: S 00881a10 = 0x401c5509 for the stone, 1.4715 for the rest
        Assert.Equal(new[] { 1.4715f, BitConverter.Int32BitsToSingle(0x401c5509), 1.4715f, 1.4715f }, Enumerable.Range(0, 4).Select(t => looks.Of(t)!.Gravity));
        // only the stone tumbles, flies with an effect and lands with one and a sound (its sn_setName name)
        var stone = looks.Of(1)!;
        Assert.Equal((new Vector3(3, 1.5f, 0), "BoulderFly", "BoulderHit", "catapult impact"),
            (stone.Rotation, stone.FlightEffect, stone.ImpactEffect, stone.ImpactSound));
        foreach (int t in new[] { 0, 2, 3 })
            Assert.Equal((Vector3.Zero, null, null, null), (looks.Of(t)!.Rotation, looks.Of(t)!.FlightEffect, looks.Of(t)!.ImpactEffect, looks.Of(t)!.ImpactSound));
    }

    [Fact]
    public void AModsTypeIsDrawnByItsOwnDataAndAnUnknownOneAsTheDefault()
    {
        var document = XDocument.Load(Document);
        document.Root!.Add(XElement.Parse("""<Type number="100" mesh="mymod/spear.glb" gravity="0.5" rotation="0 0 9" flightPFX="MySparks" impactPFX="MyDust" impactSound="my hit"/>"""),
            XElement.Parse("""<Type number="0" record="1" mesh="mymod/arrow.glb" texture="mymod/arrow.png"/>"""));
        var records = XDocument.Parse("""<Projectiles><Projectile name="CatapultStone" mesh="a.KEX"/><Projectile name="Arrow" mesh="b.KEX"/></Projectiles>""");
        var looks = ProjectileLooks.Parse(document, records);
        Assert.Equal(new ProjectileLook("type 100")
        {
            Mesh = "mymod/spear.glb", Gravity = 0.5f, Rotation = new Vector3(0, 0, 9), FlightEffect = "MySparks", ImpactEffect = "MyDust", ImpactSound = "my hit",
        }, looks.Of(100, out bool own));
        Assert.True(own);
        // an entry again replaces the base game's; what stands beside the record goes before it
        Assert.Equal(new ProjectileLook("Arrow") { Mesh = "mymod/arrow.glb", Texture = "mymod/arrow.png" }, looks.Of(0));
        // a type nobody describes: the default's, said so
        Assert.Same(looks.Of(0), looks.Of(77, out own));
        Assert.False(own);
        document.Root!.Element("Default")!.Remove();
        Assert.Null(ProjectileLooks.Parse(document, records).Of(77));
        // records 3 and 2 are not in this file
        Assert.Equal(2, looks.Problems.Count);
    }

    [Theory]
    [InlineData("""<Type mesh="a.glb"/>""")]
    [InlineData("""<Type number="5" mesh="a.glb" gravity="much"/>""")]
    [InlineData("""<Type number="5" mesh="a.glb" rotation="1 2"/>""")]
    [InlineData("""<Type number="5" record="0"/>""")]
    public void WhatCannotBeReadIsReported(string type) =>
        Assert.Single(ProjectileLooks.Parse(new XDocument(new XElement("ProjectileLooks", XElement.Parse(type))), null).Problems);

    // ── the flight ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AProjectileFliesItsArcToTheTargetInTheRemainingTicks()
    {
        var start = new Vector3(10, 5, -3);
        var target = new Vector3(40, 2, -43);
        var stone = ProjectileFlight.Launch(start, target, 20, 2.44269013f);
        AssertNear(start, stone.At(0));
        AssertNear(target, stone.At(2f));                                  // 20 ticks of 0.1 s
        // ComputeLaunchVelocity S 006a32b0: the way over the time, and g/2 T + dy/T upwards
        AssertNear(new Vector3(15, 2.44269013f - 1.5f, -20), stone.Velocity);
        Assert.Equal((start.Y + target.Y) / 2 + 2.44269013f / 2, stone.At(1f).Y, 3);
        AssertNear(target, ProjectileFlight.Launch(start, target, 10, ProjectileFlight.DefaultGravity).At(1f));
    }

    [Fact]
    public void AProjectileWithNoTicksLeftIsAtItsTargetAtOnce() =>
        AssertNear(new Vector3(40, 2, -43), ProjectileFlight.Launch(new Vector3(10, 5, -3), new Vector3(40, 2, -43), 0, 1.4715f).At(0.001f));

    [Fact]
    public void AProjectileAimsAtTheNearSideOfItsTargetsBox()
    {
        var box = new Aabb(new Vector3(-5, 0, -5), new Vector3(10, 8, 10));
        // from far along +x on the ground: the box's bottom centre pulled 0.3 of the width towards the launch point
        AssertNear(new Vector3(3, 0, 0), ProjectileFlight.ImpactPoint(box, new Vector3(100, 0, 0)));
        // from straight above: half the height up
        AssertNear(new Vector3(0, 4, 0), ProjectileFlight.ImpactPoint(box, new Vector3(0, 50, 0)));
    }

    // ── the turn, against the original's matrices ─────────────────────────────────────────────────────────────────

    // a matrix of the original (row vectors, left-handed, +z into the map) as a basis in Godot's axes: v' = v M becomes
    // S M^T S v with S = diag(1, 1, -1), the mirror the converted models went through too
    static Basis ToGodot(Vector3 rowX, Vector3 rowY, Vector3 rowZ)
    {
        static Vector3 S(Vector3 v) => new(v.X, v.Y, -v.Z);
        return new Basis(S(rowX), S(rowY), -S(rowZ));
    }

    static Vector3 Original(Vector3 godot) => new(godot.X, godot.Y, -godot.Z);

    [Fact]
    public void AnArrowIsTurnedByFromZAxisOfTheWayBack()
    {
        // Projectile::Update S 006a3400: Matrix44::FromZAxis S 006e99e0 of the position 0.1 s before minus the position
        foreach (var way in new[] { new Vector3(3, 1, -4), new Vector3(-2, -1, 5), new Vector3(0.1f, 9, 0.2f), new Vector3(1, -20, 1), new Vector3(0, 0, 1) })
        {
            var back = Original(-way).Normalized();
            var up = MathF.Abs(back.Y) > 0.9f ? new Vector3(0, 0, 1) : new Vector3(0, 1, 0);
            var x = up.Cross(back).Normalized();
            var y = back.Cross(x);
            AssertNear(ToGodot(x, y, back), ProjectileFlight.Along(way));
        }
        AssertNear(Basis.Identity, ProjectileFlight.Along(Vector3.Zero));
        // the tip leads (the converted arrow points along Godot's +z), on the arc's way at every moment
        var flight = ProjectileFlight.Launch(new Vector3(0, 5, 0), new Vector3(30, 0, 10), 15, 1.4715f);
        foreach (float t in new[] { 0f, 0.4f, 1.4f })
            AssertNear((flight.At(t) - flight.At(t - 0.1f)).Normalized(), flight.Pose(t).Basis * Vector3.Back);
        Assert.True((flight.Pose(0).Basis * Vector3.Back).Y > (flight.Pose(1.5f).Basis * Vector3.Back).Y, "it noses down");
    }

    [Fact]
    public void AStoneTumblesByYawPitchRollOfItsRates()
    {
        // Matrix44::RotationYawPitchRoll S 006e90c0 in the original's row vectors: Rz(roll) Rx(pitch) Ry(yaw)
        static Vector3 X(Vector3 v, float a) => new(v.X, v.Y * MathF.Cos(a) - v.Z * MathF.Sin(a), v.Y * MathF.Sin(a) + v.Z * MathF.Cos(a));
        static Vector3 Y(Vector3 v, float a) => new(v.X * MathF.Cos(a) + v.Z * MathF.Sin(a), v.Y, -v.X * MathF.Sin(a) + v.Z * MathF.Cos(a));
        static Vector3 Z(Vector3 v, float a) => new(v.X * MathF.Cos(a) - v.Y * MathF.Sin(a), v.X * MathF.Sin(a) + v.Y * MathF.Cos(a), v.Z);
        var angles = new Vector3(0.7f, -1.1f, 0.4f);
        Vector3 Row(Vector3 axis) => Y(X(Z(axis, angles.Z), angles.X), angles.Y);
        AssertNear(ToGodot(Row(new Vector3(1, 0, 0)), Row(new Vector3(0, 1, 0)), Row(new Vector3(0, 0, 1))), ProjectileFlight.Tumbled(angles));
        var stone = ProjectileFlight.Launch(Vector3.Zero, new Vector3(30, 0, 0), 20, 2.44269013f, angles);
        AssertNear(ProjectileFlight.Tumbled(angles * 1.5f), stone.Pose(1.5f).Basis);
    }

    [Fact]
    public void EveryProjectileDrawsThreeNumbersOfTheStreamSeeded0x7d6()
    {
        var r = new ParticleRandom(0x7d6);
        var expected = Enumerable.Range(0, 6).Select(_ => r.Unit()).ToArray();
        var random = new ParticleRandom(ProjectileFlight.TumbleSeed);
        // an arrow draws too, and does not turn
        Assert.Equal(Vector3.Zero, ProjectileFlight.Tumbling(random, Vector3.Zero).Abs());
        var most = new Vector3(3, 1.5f, 0);
        var stone = ProjectileFlight.Tumbling(random, most);
        AssertNear(new Vector3((2 * expected[3] - 1) * 3, (2 * expected[4] - 1) * 1.5f, 0), stone);
        Assert.True(MathF.Abs(stone.X) <= 3.0001f && MathF.Abs(stone.Y) <= 1.5001f && stone.X != 0);
    }

    static void AssertNear(Basis expected, Basis actual)
    {
        AssertNear(expected.X, actual.X);
        AssertNear(expected.Y, actual.Y);
        AssertNear(expected.Z, actual.Z);
    }

    static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(expected.DistanceTo(actual) < 2e-3f, $"expected {expected}, got {actual}");
}
