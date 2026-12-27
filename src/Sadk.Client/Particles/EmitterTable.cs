using System.Runtime.InteropServices;
using Godot;
using Sadk.Engine;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// What the particles of one emitter have in common, as a data texture that the display pass's particle shaders read
/// (<c>emitters</c> of <c>shaders/particles/display.gdshaderinc</c>): two texels a row, the atlas rectangle of the first frame
/// (u0, v0, u1, v1), then the width of a frame, the kind and the volume's bottom and height. A particle names its row and its
/// frame, so an instance is half as long as it would be with all of it.
/// </summary>
public sealed class EmitterTable : IDisposable
{
    /// <summary>
    /// The frames of a flip-book in one row; one with more takes the next rows as well.
    /// </summary>
    public const int Frames = 256;

    // rows beside one another, as the shader takes a row number apart
    const int Across = 32, TexelsInRow = 2;

    Vector4[] texels = [];
    Image? image;

    /// <summary>
    /// The texture. A material has to be given it again when it has grown (<see cref="Upload"/>).
    /// </summary>
    public ImageTexture Texture { get; } = new();

    public EmitterTable()
    {
        Room(1);
        Upload();
    }

    /// <summary>
    /// The rows an effect with <paramref name="frames"/> frames takes.
    /// </summary>
    public static int RowsFor(int frames) => 1 + Math.Max(0, frames - 1) / Frames;

    /// <summary>
    /// Makes room for <paramref name="rows"/> rows.
    /// </summary>
    [HotPath]
    public void Room(int rows)
    {
        int height = Math.Max(1, texels.Length / (Across * TexelsInRow));
        while (height * Across < rows) height *= 2;
        if (height * Across * TexelsInRow != texels.Length) Array.Resize(ref texels, height * Across * TexelsInRow);
    }

    /// <summary>
    /// Fills the rows of an effect from <paramref name="row"/> on.
    /// </summary>
    [HotPath]
    public void Set(int row, int frames, Vector4 rectangle, float width, int pass, bool flat, float bottom, float height)
    {
        for (int i = 0; i < RowsFor(frames); i++)
        {
            float shift = i * Frames * width;
            int at = (row + i) * TexelsInRow;
            texels[at] = new Vector4(rectangle.X + shift, rectangle.Y, rectangle.Z + shift, rectangle.W);
            texels[at + 1] = new Vector4(width, 2 * pass + (flat ? 1 : 0), bottom, height);
        }
    }

    /// <summary>
    /// Hands the rows to the graphics card; true when the texture was made anew for it.
    /// </summary>
    [HotPath]
    public bool Upload()
    {
        int width = Across * TexelsInRow, height = texels.Length / width;
        var bytes = MemoryMarshal.AsBytes(texels.AsSpan());
        if (image is null || image.GetHeight() != height)
        {
            image?.Dispose();
            image = Image.CreateFromData(width, height, false, Image.Format.Rgbaf, bytes);
            Texture.SetImage(image);
            return true;
        }
        image.SetData(width, height, false, Image.Format.Rgbaf, bytes);
        Texture.Update(image);
        return false;
    }

    public void Dispose()
    {
        image?.Dispose();
        Texture.Dispose();
    }
}
