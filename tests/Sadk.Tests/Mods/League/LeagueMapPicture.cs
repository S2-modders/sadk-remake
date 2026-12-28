using System.IO.Compression;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Design = Sadk.Tests.Mods.League.LeagueMapDesign;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// A picture of a map drawn from its data alone: a colour per cell, shaded by the slope, the trees as dots, north up. For a look
/// at the map without the game.
/// </summary>
static class LeagueMapPicture
{
    /// <summary>
    /// The picture as a PNG: <paramref name="width"/> pixels wide and as high as the map's shape asks; a width of 128 gives the square
    /// a package's preview is.
    /// </summary>
    public static byte[] Draw(S2mMap map, int width, Func<MapPos, (int R, int G, int B)> colour, IEnumerable<(int X, int Y)> trees)
    {
        float cells = map.Width, rows = map.Height * Design.Row;
        int height = width == 128 ? 128 : (int)MathF.Round(width * rows / cells);
        var rgba = new byte[width * height * 4];
        for (int py = 0; py < height; py++)
            for (int px = 0; px < width; px++)
            {
                float u = (px + 0.5f) / width * cells, v = (height - py - 0.5f) / height * rows;
                var c = Design.CellAt(u, v);
                c = new MapPos(Math.Clamp(c.X, 0, map.Width - 1), Math.Clamp(c.Y, 0, map.Height - 1));
                // light from the north-west
                float slope = Height(u - 0.35f, v + 0.35f) - Height(u + 0.35f, v - 0.35f);
                float light = Height(u, v) < map.MinHeight ? 1 : Math.Clamp(1 - slope / 7000f, 0.55f, 1.3f);
                var (r, g, b) = colour(c);
                Set(px, py, r * light, g * light, b * light);
            }
        float scale = width / cells;
        int dot = (int)MathF.Max(1, scale * 0.38f);
        foreach (var (x, y) in trees)
        {
            var (u, v) = Design.Of(new MapPos(x, y));
            int cx = (int)(u * scale), cy = height - (int)(v * scale);
            for (int dy = -dot; dy <= dot; dy++)
                for (int dx = -dot; dx <= dot; dx++)
                    if (dx * dx + dy * dy <= dot * dot) Set(cx + dx, cy + dy, 34, 74 - 8 * (dx - dy), 40);
        }
        return Png(width, height, rgba);

        float Height(float u, float v)
        {
            int vx = Math.Clamp((int)(u * 4), 0, map.VertexWidth - 1), vy = Math.Clamp((int)(v / Design.Row * 4), 0, map.VertexHeight - 1);
            return map.HeightAt(vx, vy);
        }

        void Set(int x, int y, float r, float g, float b)
        {
            if (x < 0 || y < 0 || x >= width || y >= height) return;
            int o = (y * width + x) * 4;
            (rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3]) = ((byte)Math.Clamp(r, 0, 255), (byte)Math.Clamp(g, 0, 255), (byte)Math.Clamp(b, 0, 255), 255);
        }
    }

    public static byte[] Png(int width, int height, byte[] rgba)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var head = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(head, (uint)width);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(4), (uint)height);
        (head[8], head[9]) = (8, 6);
        Chunk("IHDR", head);
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, true))
            for (int y = 0; y < height; y++)
            {
                z.WriteByte(0);
                z.Write(rgba, y * width * 4, width * 4);
            }
        Chunk("IDAT", raw.ToArray());
        Chunk("IEND", []);
        return ms.ToArray();

        void Chunk(string type, byte[] data)
        {
            Span<byte> number = stackalloc byte[4];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(number, (uint)data.Length);
            ms.Write(number);
            byte[] body = [.. System.Text.Encoding.ASCII.GetBytes(type), .. data];
            ms.Write(body);
            uint crc = 0xFFFFFFFF;
            foreach (byte b in body)
            {
                crc ^= b;
                for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
            ms.Write(number);
        }
    }
}
