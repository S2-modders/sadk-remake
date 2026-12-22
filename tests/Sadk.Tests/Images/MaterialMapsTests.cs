using Sadk.Formats.Images;
using Sadk.Formats.Images.Materials;

namespace Sadk.Tests.Images;

/// <summary>
/// The material maps generated beside a texture (<see cref="MaterialMaps"/>, docs/remake/renderer.md §25 item 5): their
/// names, their formats and chains, and which pictures get none.
/// </summary>
public class MaterialMapsTests
{
    // bright bumps on a dark ground, 128 x 64
    static RgbaImage Bumps()
    {
        var image = new RgbaImage(128, 64);
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 128; x++)
            {
                double v = 0.5 + 0.5 * Math.Sin(x * Math.PI / 8) * Math.Sin(y * Math.PI / 8);
                byte b = (byte)(40 + 180 * v);
                int o = (y * 128 + x) * 4;
                image.Pixels[o] = b; image.Pixels[o + 1] = b; image.Pixels[o + 2] = b; image.Pixels[o + 3] = 255;
            }
        return image;
    }

    static byte[] Dds(RgbaImage image) =>
        DdsFile.Create(DdsFormat.A8R8G8B8, image.Width, image.Height, new[] { DdsFile.EncodeLevel(DdsFormat.A8R8G8B8, image) }).ToArray();

    [Fact]
    public void AMapSitsBesideItsTextureUnderItsNameWithASuffix()
    {
        Assert.Equal("game/map/textures/street.normal.dds", MaterialMaps.PathOf("game/map/textures/street.dds", MaterialMaps.NormalSuffix));
        Assert.Equal("game/buildings/a.b/roof.surface.dds", MaterialMaps.PathOf("game/buildings/a.b/roof", MaterialMaps.SurfaceSuffix));
        Assert.Equal("x.height.dds", MaterialMaps.PathOf("x.DDS", MaterialMaps.HeightSuffix));
    }

    [Fact]
    public void ATilingTextureGetsThreeMapsInTheirBlockFormatsWithFullChains()
    {
        var maps = MaterialMaps.Generate(Dds(Bumps()), tiling: true);
        Assert.NotNull(maps);
        int full = MipChain.FullLength(128, 64);
        foreach (var (bytes, format) in new[] { (maps.Normal, DdsFormat.Bc5), (maps.Surface, DdsFormat.Bc5), (maps.Height!, DdsFormat.Bc4) })
        {
            var file = DdsFile.Parse(bytes);
            Assert.Equal((128, 64, format, full), (file.Width, file.Height, file.Format, file.LevelCount));
        }
    }

    [Fact]
    public void ATextureOfAModelGetsNoHeightMap() => Assert.Null(MaterialMaps.Generate(Bumps(), tiling: false).Height);

    [Fact]
    public void TheNormalsTiltOverTheBumpsAndTheSurfaceStaysInItsBounds()
    {
        var maps = MaterialMaps.Generate(Bumps(), tiling: true);
        var normal = DdsFile.Parse(maps.Normal).DecodeLevel(0);
        var surface = DdsFile.Parse(maps.Surface).DecodeLevel(0);
        int minX = 255, maxX = 0, minY = 255, maxY = 0;
        for (int i = 0; i < 128 * 64; i++)
        {
            minX = Math.Min(minX, normal.Pixels[i * 4]); maxX = Math.Max(maxX, normal.Pixels[i * 4]);
            minY = Math.Min(minY, normal.Pixels[i * 4 + 1]); maxY = Math.Max(maxY, normal.Pixels[i * 4 + 1]);
            // the roughness between 0.3 and 0.95, the occlusion never under 0.45 (two steps of the block format's error)
            Assert.InRange(surface.Pixels[i * 4], 74, 245);
            Assert.InRange(surface.Pixels[i * 4 + 1], 112, 255);
        }
        // both ways along both axes
        Assert.True(minX < 118 && maxX > 138 && minY < 118 && maxY > 138, $"x {minX}..{maxX}, y {minY}..{maxY}");
    }

    [Fact]
    public void NoMapsForWhatIsNoDdsOrTooSmall()
    {
        Assert.Null(MaterialMaps.Generate(new byte[] { (byte)'B', (byte)'M', 0, 0, 0, 0, 0, 0 }, tiling: false));
        Assert.Null(MaterialMaps.Generate(Dds(new RgbaImage(32, 128)), tiling: true));
    }
}
