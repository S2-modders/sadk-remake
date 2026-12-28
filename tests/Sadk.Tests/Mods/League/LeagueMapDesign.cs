using Sadk.Engine.Simulation;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// The ground of the map "League of Settlers" as functions of a place: the lane's line, how far a place is from the lane's rim,
/// the biome, the height. Lengths are in cells, u to the east and v to the north (a row of cells is <see cref="Row"/> high). The
/// rim is the same under a half turn around <see cref="Centre"/>, so neither team has the better ground; what lies beyond it
/// is each half's own: glaciers, snowy mountains and an ice sheet in the west, wooded hills and a lake in the middle, red mesas,
/// dunes and an oasis in the east.
/// </summary>
static class LeagueMapDesign
{
    public const int Width = 116, Height = 64;

    /// <summary>The height of a row of cells in cells.</summary>
    public const float Row = 0.8660254f;

    /// <summary>The cell of the half turn; its row is even, so the turn takes cells to cells.</summary>
    public static readonly MapPos Centre = new(57, 32);

    /// <summary>The lane's middle line runs this far to both sides of the centre, from headquarters to headquarters.</summary>
    public const float Half = 41;

    /// <summary>The ground of the lane; the water level is -100.</summary>
    public const int Floor = 600;

    const float U0 = 57, V0 = 32 * Row, Bend = 5, Wave = 64;

    // ── noise ────────────────────────────────────────────────────────────────────────────────────────────────────────

    public static float Hash(int x, int y, uint seed)
    {
        uint h = (uint)x * 0x9E3779B1u ^ (uint)y * 0x85EBCA77u ^ seed * 0xC2B2AE3Du;
        h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12; h *= 0x297A2D39u; h ^= h >> 15;
        return (h & 0xFFFFFF) / (float)0x1000000;
    }

    /// <summary>Value noise, -1 to 1.</summary>
    public static float Noise(float x, float y, uint seed)
    {
        int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y);
        float fx = x - xi, fy = y - yi, ux = fx * fx * (3 - 2 * fx), uy = fy * fy * (3 - 2 * fy);
        float a = Hash(xi, yi, seed), b = Hash(xi + 1, yi, seed), c = Hash(xi, yi + 1, seed), d = Hash(xi + 1, yi + 1, seed);
        return (a + (b - a) * ux + (c - a + (a - b - c + d) * ux) * uy) * 2f - 1f;
    }

    public static float Fbm(float x, float y, int octaves, uint seed)
    {
        float sum = 0, amp = 1, total = 0;
        for (int i = 0; i < octaves; i++)
        {
            sum += amp * Noise(x, y, seed + (uint)i * 101);
            total += amp; amp *= 0.5f; x = x * 2.03f + 17.1f; y = y * 2.03f - 9.7f;
        }
        return sum / total;
    }

    static float Ridged(float x, float y, int octaves, uint seed)
    {
        float sum = 0, amp = 1, total = 0;
        for (int i = 0; i < octaves; i++)
        {
            float n = 1 - MathF.Abs(Noise(x, y, seed + (uint)i * 131));
            sum += amp * n * n;
            total += amp; amp *= 0.5f; x = x * 2.07f + 31.3f; y = y * 2.07f + 5.9f;
        }
        return sum / total;
    }

    public static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    static float Lerp(float a, float b, float t) => a + (b - a) * t;

    // ── the lane ─────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The lane's middle line above the centre, at a distance east of it.</summary>
    public static float Line(float t) => Bend * MathF.Sin(2 * MathF.PI * t / Wave);

    /// <summary>A place beside the lane: along it (east of the centre) and across it (to the north of the line).</summary>
    public static (float U, float V) Beside(float along, float across)
    {
        float slope = Bend * 2 * MathF.PI / Wave * MathF.Cos(2 * MathF.PI * along / Wave), length = MathF.Sqrt(1 + slope * slope);
        return (U0 + along - across * slope / length, V0 + Line(along) + across / length);
    }

    public static (float U, float V) Of(MapPos c) => (c.X + 0.5f * (c.Y & 1), c.Y * Row);

    public static (float U, float V) Of(FinePos v) => (v.X / 4f + ((v.Y & 1) != 0 ? 0.125f : 0), v.Y / 4f * Row);

    public static MapPos CellAt(float u, float v)
    {
        int y = (int)MathF.Round(v / Row);
        return new MapPos((int)MathF.Round(u - 0.5f * (y & 1)), y);
    }

    /// <summary>The cell a half turn around the centre takes a cell to: the other team's.</summary>
    public static MapPos Turned(MapPos c) => new(2 * Centre.X - c.X - (c.Y & 1), 2 * Centre.Y - c.Y);

    /// <summary>The cell for team 0 at a place beside the lane, or the same for team 1.</summary>
    public static MapPos CellFor(int team, float along, float across)
    {
        var (u, v) = Beside(along, across);
        var c = CellAt(u, v);
        return team == 0 ? c : Turned(c);
    }

    /// <summary>Where the headquarters and the tower stand: along the lane from its middle and across it, team 0's.</summary>
    public const float BaseAlong = -Half, TowerAlong = -24, TowerAcross = 2.5f, YardRadius = 9;

    // of two mirrored places the same: the rim's unevenness must not favour a team
    static float Even(float du, float dv, float scale, uint seed) =>
        0.5f * (Fbm(du / scale, dv / scale, 2, seed) + Fbm(-du / scale, -dv / scale, 2, seed));

    /// <summary>
    /// How far a place lies beyond the lane's rim in cells; below zero on the lane and in the yards. And the nearest place on
    /// the lane's line.
    /// </summary>
    public static (float Beyond, float Along) Rim(float u, float v)
    {
        float du = u - U0, dv = v - V0, best = float.MaxValue, at = 0;
        for (float t = -Half; t <= Half; t += 0.25f)
        {
            float dx = du - t, dy = dv - Line(t), q = dx * dx + dy * dy;
            if (q < best) (best, at) = (q, t);
        }
        float uneven = Even(du, dv, 4.5f, 501);
        float half = 4.6f + 1.4f * (1 - Smooth(6, 14, MathF.Abs(at)));
        float d = MathF.Sqrt(best) - half - 0.8f * uneven;
        foreach (int side in new[] { 1, -1 })
        {
            float bx = du * side - BaseAlong, by = dv * side - Line(BaseAlong);
            d = Joined(d, MathF.Sqrt(bx * bx + by * by) - YardRadius - 1.0f * uneven);
            var (tu, tv) = Beside(TowerAlong, TowerAcross);
            float tx = du * side - (tu - U0), ty = dv * side - (tv - V0);
            d = Joined(d, MathF.Sqrt(tx * tx + ty * ty) - 4.6f);
        }
        return (d, at);

        // the union of two areas with its inner corner rounded
        static float Joined(float a, float b)
        {
            const float round = 2;
            float h = Math.Max(round - MathF.Abs(a - b), 0) / round;
            return MathF.Min(a, b) - h * h * round / 4;
        }
    }

    /// <summary>How far the road along the lane's middle reaches to both sides.</summary>
    public const float RoadHalf = 2.7f;

    // ── the biomes ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// How much of a place is snow and how much sand (0 to 1); the rest is meadow. The seams are abrupt, on purpose: two lines across
    /// the map with a slight wave, 14 cells on both sides of the middle.
    /// </summary>
    public static (float Snow, float Sand) Biome(float u, float v)
    {
        float du = u - U0 + 0.12f * (v - V0) + 1.6f * Fbm(u / 5, v / 5, 2, 601);
        return (1 - Smooth(-15.2f, -12.8f, du), Smooth(12.8f, 15.2f, du));
    }

    /// <summary>
    /// Whether a place is on the oasis: a crescent of green islands in the lagoon beside team 1's yard; the value above zero from its
    /// edge to its middle (1).
    /// </summary>
    public static float Oasis(float u, float v, float beyond)
    {
        if (u - U0 < 27 || Seaward(u, v) <= 0) return 0;
        float across = 1 - MathF.Abs(beyond - 5.2f) / 1.9f, open = Fbm(u / 4.5f, v / 4.5f, 2, 641);
        return Math.Clamp(across + 0.9f * open + 0.1f, 0, 1) * Smooth(27, 30, u - U0);
    }

    /// <summary>
    /// The mesas of the desert, in two steps with level tops between the dunes: the first rises from 4.6 to 5.6, the second from 8.2
    /// to 9.2.
    /// </summary>
    public static float Table(float u, float v, float beyond) => MathF.Min(beyond, 6) + 11 * Fbm(u / 8, v / 8, 2, 731);

    /// <summary>The place on the wall behind the middle of the lane where the gate stands: level ground of a few cells.</summary>
    public const float GateAcross = 8.8f;

    /// <summary>
    /// Whether a place beyond the rim is on the water's side: the south, the ends of the map behind the headquarters excepted.
    /// Above zero: water; the value in cells.
    /// </summary>
    public static float Seaward(float u, float v)
    {
        float du = u - U0, line = Line(Math.Clamp(du, -Half, Half)) - 0.9f * Math.Max(0, MathF.Abs(du) - Half);
        return line - (v - V0) + 0.8f * Noise(u / 3, v / 3, 611);
    }

    /// <summary>How wide the ice sheet is before the open water.</summary>
    static float IceWidth(float u, float v, float snow) => (7.5f + 3 * Fbm(u / 6, v / 6, 2, 621)) * snow;

    /// <summary>Whether a place is on the ice sheet.</summary>
    public static bool OnIce(float u, float v, float beyond, float snow) => beyond > 0 && Seaward(u, v) > 0 && beyond < IceWidth(u, v, snow);

    public static float HeightAt(float u, float v)
    {
        var (d, _) = Rim(u, v);
        float floor = Floor + 45 * Fbm(u / 6, v / 6, 2, 701);
        if (d <= -0.2f) return floor;
        var (snow, sand) = Biome(u, v);
        float meadow = 1 - snow - sand;
        float sea = Smooth(-0.5f, 0.5f, Seaward(u, v));
        float land = sea < 1 ? Land() : 0, water = sea > 0 ? Water() : 0;
        return Lerp(land, water, sea);

        // the wall at the rim and what rises behind it
        float Land()
        {
            float wall = (5800 * snow + 4700 * meadow + 5600 * sand) * Smooth(-0.1f, 1.3f, d);
            float far = Smooth(2.5f, 15, d), rough = Smooth(0.5f, 2, d);
            float peaks = (2500 + 11500 * Ridged(u / 10, v / 10, 3, 711)) * far;
            var (gu, gv) = Beside(0, GateAcross);
            float level = Smooth(1.6f, 3.4f, MathF.Sqrt((u - gu) * (u - gu) + (v - gv) * (v - gv)));
            float hills = 2600 * (0.5f + 0.5f * Fbm(u / 8, v / 8, 2, 721)) * far * level;
            float table = Table(u, v, d);
            float mesa = 3600 * Smooth(4.6f, 5.6f, table) + 3400 * Smooth(8.2f, 9.2f, table) + 1900 * Ridged(u / 9 + v / 14, v / 6, 1, 741) * Smooth(3, 6, d) * (1 - Smooth(4.6f, 5.6f, table));
            return floor + wall + peaks * snow + hills * meadow + mesa * sand
                + rough * level * 260 * Fbm(u / 1.7f, v / 1.7f, 2, 751) * (0.4f + 0.6f * snow);
        }

        // the ice sheet, the lake, the river, each with its islands
        float Water()
        {
            float bed = Lerp(-2600, -1500, sand) + 350 * Fbm(u / 5, v / 5, 2, 761);
            float shore = Math.Max(bed, floor - 1300 * Math.Max(0, d));
            float isle = Smooth(0.18f, 0.5f, Fbm(u / 6.5f, v / 6.5f, 2, 771)) * Smooth(5.5f, 8, d) * (1 - snow) * (1 - Smooth(24, 28, u - U0));
            float h = Lerp(Lerp(shore, 750, isle), 620, Smooth(0.25f, 0.6f, Oasis(u, v, d)));
            float ice = IceWidth(u, v, snow);
            return ice <= 0 ? h : Lerp(Lerp(floor, 380, Smooth(0, 1, d)), h, Smooth(ice - 0.3f, ice + 0.5f, d));
        }
    }
}
