namespace Sadk.Formats.Images.Materials;

/// <summary>An image as 32-bit float planes, 0..1 per channel, straight (never premultiplied) alpha.</summary>
public sealed class FloatImage
{
    public int Width { get; }
    public int Height { get; }
    public int Channels { get; }
    /// <summary>Base colour and emissive are sRGB; every other map is linear.</summary>
    public bool Srgb { get; set; }
    public float[][] Planes { get; }

    public FloatImage(int width, int height, int channels, bool srgb = false)
    {
        Width = width; Height = height; Channels = channels; Srgb = srgb;
        Planes = new float[channels][];
        for (int c = 0; c < channels; c++) Planes[c] = new float[width * height];
    }

    public static FloatImage Plane(int w, int h, float fill = 0)
    {
        var img = new FloatImage(w, h, 1);
        if (fill != 0) Array.Fill(img.Planes[0], fill);
        return img;
    }

    public FloatImage Crop(int x0, int y0, int w, int h)
    {
        var o = new FloatImage(w, h, Channels, Srgb);
        for (int c = 0; c < Channels; c++)
            for (int y = 0; y < h; y++)
                Array.Copy(Planes[c], (y0 + y) * Width + x0, o.Planes[c], y * w, w);
        return o;
    }
}
