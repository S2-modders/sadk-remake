using BCnEncoder.Decoder;
using BCnEncoder.Shared.ImageFiles;
using Sadk.Formats.Images.Materials;
using StbImageSharp;
using StbImageWriteSharp;

namespace Pbr.Core;

/// <summary>Reading and writing a <see cref="FloatImage"/> for the prototype: DDS and the common picture formats in, PNG out.</summary>
public static class FloatImageFiles
{
    public static FloatImage Load(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == ".dds" ? LoadDds(path) : LoadStb(path);
    }

    static FloatImage LoadDds(string path)
    {
        using var fs = File.OpenRead(path);
        var dds = DdsFile.Load(fs);
        var px = new BcDecoder().Decode(dds); // mip 0 of the first surface
        int w = (int)dds.header.dwWidth, h = (int)dds.header.dwHeight;
        var img = new FloatImage(w, h, 4, srgb: true);
        for (int i = 0; i < w * h; i++)
        {
            img.Planes[0][i] = px[i].r / 255f; img.Planes[1][i] = px[i].g / 255f;
            img.Planes[2][i] = px[i].b / 255f; img.Planes[3][i] = px[i].a / 255f;
        }
        return img;
    }

    static FloatImage LoadStb(string path)
    {
        using var fs = File.OpenRead(path);
        var r = ImageResult.FromStream(fs, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
        var img = new FloatImage(r.Width, r.Height, 4, srgb: true);
        for (int i = 0; i < r.Width * r.Height; i++)
            for (int c = 0; c < 4; c++) img.Planes[c][i] = r.Data[i * 4 + c] / 255f;
        return img;
    }

    /// <summary>Writes an 8-bit PNG. One channel is written as grey, three or four as RGB(A).</summary>
    public static void SavePng(this FloatImage image, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var fs = File.Create(path);
        WritePng(image, fs);
    }

    public static byte[] EncodePng(this FloatImage image)
    {
        using var ms = new MemoryStream();
        WritePng(image, ms);
        return ms.ToArray();
    }

    static void WritePng(FloatImage image, Stream fs)
    {
        int n = image.Width * image.Height;
        var data = new byte[n * 4];
        for (int i = 0; i < n; i++)
        {
            for (int c = 0; c < 3; c++)
                data[i * 4 + c] = ToByte(image.Planes[image.Channels == 1 ? 0 : Math.Min(c, image.Channels - 1)][i]);
            data[i * 4 + 3] = image.Channels == 4 ? ToByte(image.Planes[3][i]) : (byte)255;
        }
        new ImageWriter().WritePng(data, image.Width, image.Height, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, fs);
    }

    static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
}
