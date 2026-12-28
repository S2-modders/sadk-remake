using Core.MapEditor.Content;
using Sadk.Engine.Content;
using Sadk.Formats.Images;
using Design = Sadk.Tests.Mods.League.LeagueMapDesign;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// The ground textures the map "League of Settlers" brings (docs/remake/map-editor.md §4.4), painted here by formula, so nothing of
/// the game's pictures is in the repository: the base game's snow and ice block walking, its sands carry no building, and it has no red rock. They go into
/// the package as the map's own content, as the map editor would have made them, and can be changed there.
/// </summary>
static class LeagueMapGround
{
    public const string Ice = "ice", Glacier = "glacier", Snow = "snow", Sand = "sand", Path = "path", RedRock = "redrock", IceFlags = "flags_ice", MeadowFlags = "flags_meadow", SandFlags = "flags_sand";

    /// <summary>The map's content mod with every texture.</summary>
    public static OwnContent Content(Guid map) => new(OwnContent.IdOf(map),
    [
        Texture(Ice, "Ice of the lane", "Eis der Straße", 1024, 0.042f, 5, IceAt),
        Texture(Glacier, "Glacier", "Gletscher", 512, 0.07f, 9, GlacierAt),
        Texture(Snow, "Hard snow", "Harter Schnee", 512, 0.05f, 4, SnowAt),
        Texture(Sand, "Firm sand", "Fester Sand", 512, 0.05f, 3, SandAt),
        Texture(Path, "Trodden earth", "Festgetretene Erde", 512, 0.06f, 5, PathAt),
        Texture(RedRock, "Red rock", "Roter Fels", 512, 0.05f, 14, RedRockAt),
        Texture(IceFlags, "Flagstones in the snow", "Steinplatten im Schnee", 512, 0.085f, 8, (u, v) => Flags(u, v, (112, 128, 150), (86, 100, 124), (206, 220, 236))),
        Texture(MeadowFlags, "Flagstones in the meadow", "Steinplatten in der Wiese", 512, 0.085f, 8, (u, v) => Flags(u, v, (166, 160, 146), (134, 128, 114), (84, 118, 44))),
        Texture(SandFlags, "Flagstones in the sand", "Steinplatten im Sand", 512, 0.085f, 8, (u, v) => Flags(u, v, (176, 112, 78), (142, 84, 60), (214, 180, 124))),
    ], []);

    /// <summary>The colour picture of a texture, for a look at it.</summary>
    public static RgbaImage Picture(OwnTexture t) => TextureMaking.Decode(t.Picture);

    // a place of the picture's tile, 0 to 1 both ways: its colour and how high it lies (0 to 1)
    delegate (float R, float G, float B, float Height) Paint(float u, float v);

    static OwnTexture Texture(string key, string en, string de, int side, float scale, double relief, Paint paint)
    {
        var picture = new RgbaImage(side, side);
        var height = new RgbaImage(side, side);
        Parallel.For(0, side, y =>
        {
            for (int x = 0; x < side; x++)
            {
                var (r, g, b, h) = paint((x + 0.5f) / side, (y + 0.5f) / side);
                int i = (y * side + x) * 4;
                (picture.Pixels[i], picture.Pixels[i + 1], picture.Pixels[i + 2], picture.Pixels[i + 3]) = (Byte(r), Byte(g), Byte(b), 255);
                height.Pixels[i] = height.Pixels[i + 1] = height.Pixels[i + 2] = Byte(h * 255);
                height.Pixels[i + 3] = 255;
            }
        });
        // the relief at 512 at most: the light needs no more, and the package carries it
        int fine = Math.Min(side, 512);
        var maps = TextureMaking.Maps(TextureMaking.Fit(picture, fine, fine), ReliefSource.Generated, null, ReliefSource.Given, TextureMaking.Fit(height, fine, fine), relief);
        return TextureMaking.Make(new OwnTexture
        {
            Key = key, Names = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["en"] = en, ["de"] = de },
            ForBuilding = true, TexScale = scale, NrmScale = scale, Picture = [], MiniMapColor = TextureMaking.MeanColour(picture),
        }, new TextureImages(picture, maps.Normal, null));

        static byte Byte(float v) => (byte)Math.Clamp(v + 0.5f, 0, 255);
    }

    // ── the pictures; the terrain's light makes them about a third brighter ──────────────────────────────────────────

    static (float, float, float, float) IceAt(float u, float v) => IceOf(u, v, (92, 146, 186), (150, 192, 216), 1, 811);

    static (float, float, float, float) GlacierAt(float u, float v) => IceOf(u, v, (70, 128, 176), (158, 200, 224), 1.5f, 821);

    static (float, float, float, float) IceOf(float u, float v, (float R, float G, float B) deep, (float R, float G, float B) pale, float rough, uint seed)
    {
        float bu = u + 0.09f * Tiled(u, v, 4, 4, seed), bv = v + 0.09f * Tiled(u, v, 4, 4, seed + 7);
        float cloud = Math.Clamp(0.5f + 0.55f * Tiled(u, v, 5, 4, seed + 11), 0, 1);
        // long cracks around plates, finer ones within some of the plates
        var (far, plate) = Cells(bu, bv, 4, seed + 21);
        var (near, _) = Cells(bu, bv, 13, seed + 22);
        float wide = 0.006f + 0.02f * Math.Max(0, Tiled(u, v, 6, 2, seed + 31)), open = Design.Smooth(-0.5f, 0.1f, Tiled(u, v, 5, 2, seed + 32));
        float crack = open * (0.8f * MathF.Exp(-Square(far / wide)) + 0.22f * MathF.Exp(-Square(far / (wide * 6))));
        float fine = 0.30f * MathF.Exp(-Square(near / 0.035f)) * Design.Smooth(0.55f, 0.95f, plate + 0.5f * Tiled(u, v, 5, 2, seed + 41));
        float white = Math.Clamp(0.85f * crack + fine, 0, 1);
        float scratch = 6 * Tiled(u, v, 40, 2, seed + 51) + 5 * Tiled(u, v, 90, 1, seed + 52);
        float shade = 0.95f + 0.10f * plate;
        return (Mix(deep.R, pale.R, cloud) * shade * (1 - white) + 216 * white + scratch,
            Mix(deep.G, pale.G, cloud) * shade * (1 - white) + 232 * white + scratch,
            Mix(deep.B, pale.B, cloud) * shade * (1 - white) + 243 * white + scratch,
            Math.Clamp(0.55f + rough * (0.12f * (plate - 0.5f) + 0.10f * Tiled(u, v, 8, 3, seed + 61)) - 0.22f * MathF.Exp(-Square(far / wide)) - 0.08f * fine, 0, 1));
    }

    static (float, float, float, float) SnowAt(float u, float v)
    {
        float drift = Tiled(u, v, 3, 4, 841);
        // the wind's ripples, lying across it, here and there
        float bend = 0.10f * Tiled(u, v, 3, 3, 842), ripple = 0.5f + 0.5f * MathF.Sin(2 * MathF.PI * (9 * v + 3 * u + 9 * bend));
        float some = Design.Smooth(-0.15f, 0.35f, Tiled(u, v, 4, 2, 843));
        float h = 0.45f + 0.30f * drift + 0.12f * ripple * some + 0.05f * Tiled(u, v, 60, 2, 844);
        float light = Math.Clamp(0.5f + 0.8f * drift + 0.35f * (ripple - 0.5f) * some, 0, 1), grain = 5 * Tiled(u, v, 200, 1, 845);
        float spark = Design.Hash((int)(u * 512), (int)(v * 512), 846) > 0.996f ? 26 : 0;
        return (Mix(146, 184, light) + grain + spark, Mix(162, 194, light) + grain + spark, Mix(184, 206, light) + grain + spark, Math.Clamp(h, 0, 1));
    }

    static (float, float, float, float) SandAt(float u, float v)
    {
        float broad = Tiled(u, v, 3, 3, 861), bend = 0.13f * Tiled(u, v, 4, 3, 862);
        float wave = MathF.Sin(2 * MathF.PI * (16 * v + 5 * u + 12 * bend)), some = Design.Smooth(-0.30f, 0.30f, Tiled(u, v, 3, 2, 863));
        float ripple = 0.5f + 0.5f * (wave + 0.35f * MathF.Cos(4 * MathF.PI * (16 * v + 5 * u + 12 * bend)));   // steep on one side
        float light = Math.Clamp(0.5f + 0.55f * broad + 0.22f * (ripple - 0.5f) * some, 0, 1), grain = 9 * Tiled(u, v, 220, 1, 864) + 5 * Tiled(u, v, 90, 1, 865);
        var (_, stone) = Cells(u, v, 26, 866);
        var (r, g, b) = (Mix(188, 220, light) + grain, Mix(152, 188, light) + grain, Mix(88, 122, light) + 0.8f * grain);
        return stone > 0.985f && Near(u, v, 26, 866) < 0.16f ? (138, 106, 74, 0.72f) : (r, g, b, Math.Clamp(0.45f + 0.18f * broad + 0.16f * ripple * some, 0, 1));
    }

    static (float, float, float, float) PathAt(float u, float v)
    {
        float broad = Tiled(u, v, 3, 4, 871), worn = 10 * Tiled(u, v, 60, 2, 872) + 8 * Tiled(u, v, 180, 1, 873);
        float light = Math.Clamp(0.5f + 0.6f * broad, 0, 1), grass = 0.45f * Design.Smooth(0.05f, 0.55f, Tiled(u, v, 9, 4, 874) + 0.35f * Tiled(u, v, 64, 1, 875));
        var (edge, own) = Cells(u, v, 40, 876);
        float stone = own > 0.93f ? Design.Smooth(0.10f, 0.22f, edge) : 0;
        float r = Mix(Mix(128, 160, light) + worn, 88 + 2 * worn, grass), g = Mix(Mix(100, 130, light) + worn, 122 + 2 * worn, grass), b = Mix(Mix(66, 90, light) + worn, 40 + worn, grass);
        return (Mix(r, 150 + worn, 0.7f * stone), Mix(g, 134 + worn, 0.7f * stone), Mix(b, 108 + worn, 0.7f * stone), Math.Clamp(0.40f + 0.15f * broad + 0.18f * grass + 0.25f * stone, 0, 1));
    }

    static (float, float, float, float) RedRockAt(float u, float v)
    {
        float bu = u + 0.05f * Tiled(u, v, 5, 4, 891), bv = v + 0.05f * Tiled(u, v, 5, 4, 892);
        var (wide, plate) = Cells(bu, bv, 5, 893);
        float layer = 0.5f + 0.5f * Tiled(u + 0.12f * Tiled(u, v, 3, 3, 896), v, 9, 4, 897), rough = Tiled(u, v, 24, 4, 895);
        float open = Design.Smooth(-0.1f, 0.4f, Tiled(u, v, 6, 2, 898)), crack = open * MathF.Exp(-Square(wide / 0.05f));
        float light = Math.Clamp(0.25f * plate + 0.55f * layer + 0.10f + 0.40f * rough, 0, 1), dark = 1 - 0.40f * crack;
        return (Mix(132, 200, light) * dark + 8 * rough, Mix(64, 116, light) * dark + 6 * rough, Mix(42, 74, light) * dark + 5 * rough,
            Math.Clamp(0.25f * plate + 0.35f * layer + 0.22f * rough + 0.25f - 0.25f * crack, 0, 1));
    }

    static (float, float, float, float) Flags(float u, float v, (float R, float G, float B) light, (float R, float G, float B) dark, (float R, float G, float B) joint)
    {
        float bu = u + 0.012f * Tiled(u, v, 9, 2, 881), bv = v + 0.012f * Tiled(u, v, 9, 2, 882);
        var (edge, own) = Cells(bu, bv, 5, 883);
        float stone = Design.Smooth(0.035f, 0.085f, edge + 0.03f * Tiled(u, v, 24, 2, 884)), worn = 14 * Tiled(u, v, 12, 3, 885) + 9 * Tiled(u, v, 70, 1, 886);
        float rim = 1 - 0.22f * (1 - Design.Smooth(0.07f, 0.26f, edge));
        float r = Mix(dark.R, light.R, own) * rim + worn, g = Mix(dark.G, light.G, own) * rim + worn, b = Mix(dark.B, light.B, own) * rim + worn;
        float loose = 16 * Tiled(u, v, 30, 2, 887);
        return (Mix(joint.R + loose, r, stone), Mix(joint.G + loose, g, stone), Mix(joint.B + loose, b, stone),
            Math.Clamp(0.25f + 0.5f * stone * rim + 0.05f * Tiled(u, v, 40, 2, 888) + 0.10f * own * stone, 0, 1));
    }

    // ── noise that repeats at the tile's edges ───────────────────────────────────────────────────────────────────────

    static float Mix(float a, float b, float t) => a + (b - a) * t;

    static float Square(float x) => x * x;

    // value noise in octaves, -1 to 1; the first has this many steps in the tile
    static float Tiled(float u, float v, int steps, int octaves, uint seed)
    {
        float sum = 0, amp = 1, total = 0;
        for (int i = 0; i < octaves; i++, steps *= 2, amp *= 0.5f)
        {
            float x = u * steps, y = v * steps;
            int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y);
            float fx = x - xi, fy = y - yi, ux = fx * fx * (3 - 2 * fx), uy = fy * fy * (3 - 2 * fy);
            float a = At(xi, yi), b = At(xi + 1, yi), c = At(xi, yi + 1), d = At(xi + 1, yi + 1);
            sum += amp * ((a + (b - a) * ux + (c - a + (a - b - c + d) * ux) * uy) * 2 - 1);
            total += amp;

            float At(int px, int py) => Design.Hash(Wrap(px, steps), Wrap(py, steps), seed + (uint)i * 101);
        }
        return sum / total;
    }

    static int Wrap(int i, int n) => ((i % n) + n) % n;

    // the plates around scattered points: how far a place is from the nearest border of its plate (in plates), and the plate's own number, 0 to 1
    static (float Edge, float Own) Cells(float u, float v, int across, uint seed)
    {
        float x = u * across, y = v * across, best = float.MaxValue, own = 0, nx = 0, ny = 0;
        int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y);
        for (int cy = yi - 1; cy <= yi + 1; cy++)
            for (int cx = xi - 1; cx <= xi + 1; cx++)
            {
                var (px, py) = Point(cx, cy);
                float d = Square(px - x) + Square(py - y);
                if (d < best) (best, nx, ny, own) = (d, px, py, Design.Hash(Wrap(cx, across), Wrap(cy, across), seed + 3));
            }
        float edge = 8;
        for (int cy = yi - 2; cy <= yi + 2; cy++)
            for (int cx = xi - 2; cx <= xi + 2; cx++)
            {
                var (px, py) = Point(cx, cy);
                float dx = px - nx, dy = py - ny, between = MathF.Sqrt(dx * dx + dy * dy);
                if (between > 0.0001f) edge = MathF.Min(edge, ((nx + px) / 2 - x) * dx / between + ((ny + py) / 2 - y) * dy / between);
            }
        return (MathF.Max(0, edge), own);

        (float X, float Y) Point(int cx, int cy) =>
            (cx + 0.15f + 0.7f * Design.Hash(Wrap(cx, across), Wrap(cy, across), seed), cy + 0.15f + 0.7f * Design.Hash(Wrap(cx, across), Wrap(cy, across), seed + 1));
    }

    // how far a place is from its plate's point
    static float Near(float u, float v, int across, uint seed)
    {
        float x = u * across, y = v * across, best = float.MaxValue;
        for (int cy = (int)MathF.Floor(y) - 1; cy <= (int)MathF.Floor(y) + 1; cy++)
            for (int cx = (int)MathF.Floor(x) - 1; cx <= (int)MathF.Floor(x) + 1; cx++)
                best = MathF.Min(best, Square(cx + 0.15f + 0.7f * Design.Hash(Wrap(cx, across), Wrap(cy, across), seed) - x)
                    + Square(cy + 0.15f + 0.7f * Design.Hash(Wrap(cx, across), Wrap(cy, across), seed + 1) - y));
        return MathF.Sqrt(best);
    }
}
