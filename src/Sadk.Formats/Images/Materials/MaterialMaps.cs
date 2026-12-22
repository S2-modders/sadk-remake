namespace Sadk.Formats.Images.Materials;

/// <summary>
/// The material maps of one texture, each a DDS with its full mip chain (docs/remake/renderer.md §25 item 5).
/// </summary>
/// <param name="Normal">BC5: the normal's x in red and its y in green (y along +v, as the pictures are stored); z is rebuilt</param>
/// <param name="Surface">BC5: the roughness in red, the occlusion in green</param>
/// <param name="Height">BC4: the height, white the top; only for a tiling texture</param>
public sealed record MaterialMapSet(byte[] Normal, byte[] Surface, byte[]? Height);

/// <summary>
/// The material maps the remake generates from a texture of the player's installation: a normal map, a roughness and
/// an occlusion map and, for a tiling texture, a height map, worked out from the one picture by <see cref="Generators"/>
/// (the picture's light taken out, heights from bands of its luminance, the normals and the occlusion from the heights,
/// the roughness from the colour). They sit beside the texture under its name with a suffix before the extension
/// (<c>street.dds</c>: <c>street.normal.dds</c>, <c>street.surface.dds</c>, <c>street.height.dds</c>), in the block
/// formats made for such maps: BC5 for the two two-channel maps, BC4 for the height. The maps are pictures, not game
/// logic: they need not be the same on every processor.
/// </summary>
public static class MaterialMaps
{
    /// <summary>The name part of a texture's normal map: <c>x.dds</c> has <c>x.normal.dds</c>.</summary>
    public const string NormalSuffix = ".normal";

    /// <summary>The name part of a texture's roughness and occlusion map.</summary>
    public const string SurfaceSuffix = ".surface";

    /// <summary>The name part of a tiling texture's height map.</summary>
    public const string HeightSuffix = ".height";

    /// <summary>
    /// The largest edge a map is generated at: a larger texture is scaled down first (the shader stretches the map over
    /// the texture's coordinates).
    /// </summary>
    public const int MaxEdge = 1024;

    /// <summary>The smallest edge a texture needs to get maps: below it there is no surface detail to read.</summary>
    public const int MinEdge = 64;

    /// <summary>
    /// The logical path of a map beside <paramref name="texture"/>: its extension replaced by
    /// <paramref name="suffix"/> and <c>.dds</c>.
    /// </summary>
    public static string PathOf(string texture, string suffix)
    {
        int dot = texture.LastIndexOf('.');
        return (dot > texture.LastIndexOf('/') ? texture[..dot] : texture) + suffix + ".dds";
    }

    /// <summary>
    /// The maps of a texture given as a DDS file, or null when it gets none: a file that is
    /// no DDS (<c>game/animals/pig.dds</c> holds a BMP), a cube map, or one smaller than <see cref="MinEdge"/>. <paramref name="tiling"/> says that the picture repeats (the ground's and the streets'
    /// textures): the filters then wrap around its edges and it gets a height map.
    /// </summary>
    public static MaterialMapSet? Generate(byte[] dds, bool tiling)
    {
        if (!DdsFile.IsDds(dds)) return null;
        var file = DdsFile.Parse(dds);
        if (file.IsCubeMap || file.Width < MinEdge || file.Height < MinEdge) return null;
        return Generate(file.DecodeLevel(0), tiling);
    }

    /// <summary>
    /// The maps of a picture (<see cref="Generate(byte[], bool)"/>); never null.
    /// </summary>
    public static MaterialMapSet Generate(RgbaImage picture, bool tiling)
    {
        var src = ToFloat(picture);
        if (src.Width > MaxEdge || src.Height > MaxEdge)
            src = Filters.ResizeLanczos(src, Math.Min(src.Width, MaxEdge), Math.Min(src.Height, MaxEdge), tiling);
        var colour = Generators.Delight(src, new Generators.DelightParams(), tiling);
        var height = Generators.Height(colour, new Generators.HeightParams(), tiling);
        var normal = Generators.Normal(height, new Generators.NormalParams(Strength: 4f, DirectX: true), tiling);
        var occlusion = Generators.AmbientOcclusion(height, new Generators.AoParams(K: 3f), tiling);
        var rough = Generators.Roughness(colour, new Generators.RoughnessParams(R0: 0.62f, A: 0.9f, B: 0.6f), tiling);
        int w = src.Width, h = src.Height, n = w * h;
        var normalPicture = new RgbaImage(w, h);
        var surfacePicture = new RgbaImage(w, h);
        var heightPicture = tiling ? new RgbaImage(w, h) : null;
        for (int i = 0; i < n; i++)
        {
            int o = i * 4;
            normalPicture.Pixels[o] = Byte(normal.Planes[0][i]);
            normalPicture.Pixels[o + 1] = Byte(normal.Planes[1][i]);
            normalPicture.Pixels[o + 2] = 255;
            normalPicture.Pixels[o + 3] = 255;
            // the roughness kept off both ends (a mirror or chalk is neither wood nor stone); the occlusion never fully
            // dark: the picture's own shading is still in its colour
            surfacePicture.Pixels[o] = Byte(Math.Clamp(rough.Planes[0][i], 0.3f, 0.95f));
            surfacePicture.Pixels[o + 1] = Byte(0.45f + 0.55f * occlusion.Planes[0][i]);
            surfacePicture.Pixels[o + 3] = 255;
            if (heightPicture is not null)
            {
                byte v = Byte(height.Planes[0][i]);
                heightPicture.Pixels[o] = heightPicture.Pixels[o + 1] = heightPicture.Pixels[o + 2] = v;
                heightPicture.Pixels[o + 3] = 255;
            }
        }
        return new MaterialMapSet(Dds(DdsFormat.Bc5, normalPicture), Dds(DdsFormat.Bc5, surfacePicture),
            heightPicture is null ? null : Dds(DdsFormat.Bc4, heightPicture));
    }

    static FloatImage ToFloat(RgbaImage picture)
    {
        int n = picture.Width * picture.Height;
        var image = new FloatImage(picture.Width, picture.Height, 4, srgb: true);
        var p = picture.Pixels;
        for (int i = 0; i < n; i++)
            for (int c = 0; c < 4; c++)
                image.Planes[c][i] = p[i * 4 + c] / 255f;
        return image;
    }

    static byte Byte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

    // the picture with its full chain, every level filtered from the one above
    static byte[] Dds(DdsFormat format, RgbaImage top)
    {
        var levels = new List<byte[]> { DdsFile.EncodeLevel(format, top) };
        foreach (var level in MipChain.Below(top)) levels.Add(DdsFile.EncodeLevel(format, level));
        return DdsFile.Create(format, top.Width, top.Height, levels).ToArray();
    }
}
