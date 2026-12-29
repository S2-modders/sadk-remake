using Godot;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// Where the blocks of a palette atlas go and which are free (docs/remake/renderer.md §9; animation-models.md §3.15 part
/// 5): blocks of 16 × 16 texels in an atlas that starts with <c>side</c> blocks per row and column, handed out in the
/// original's packing order for equal blocks (<c>CTextureAtlas::InsertNode</c> S 004ee1d0, the binary split: the first row
/// left to right, then alternately a column and a row of the rest), and given back when a settler goes, which the original
/// never does. The original's atlas holds 4096 palettes over a scene's life; this one doubles when it is full
/// (<see cref="Grow"/>), and a block keeps its place for as long as it is held. Plain C#.
/// </summary>
public sealed class PaletteBlocks
{
    readonly List<(int X, int Y)> order;
    readonly Dictionary<(int X, int Y), int> indices = new();
    readonly SortedSet<int> free = new();
    int next;

    /// <param name="side">blocks per row and column at first (1024 / 16 = 64 for the original's atlas)</param>
    public PaletteBlocks(int side)
    {
        Columns = Rows = side;
        order = PackingOrder(side);
        for (int i = 0; i < order.Count; i++) indices.Add(order[i], i);
    }

    /// <summary>
    /// Blocks in a row of the atlas.
    /// </summary>
    public int Columns { get; private set; }

    /// <summary>
    /// Rows of blocks in the atlas.
    /// </summary>
    public int Rows { get; private set; }

    public int Capacity => Columns * Rows;

    /// <summary>
    /// Blocks in use.
    /// </summary>
    public int Used => next - free.Count;

    /// <summary>
    /// A free block (the first of the packing order that was freed, else the next one never used), or null when the atlas is
    /// full.
    /// </summary>
    public (int X, int Y)? Take()
    {
        if (free.Count > 0)
        {
            int i = free.Min;
            free.Remove(i);
            return order[i];
        }
        if (next >= order.Count) return null;
        return order[next++];
    }

    /// <summary>
    /// Doubles the atlas, downwards while it is as wide as high, else to the right; the new blocks follow the old ones row by
    /// row, and every block handed out stays where it is.
    /// </summary>
    public void Grow()
    {
        int columns = Columns, rows = Rows;
        if (columns < rows) Columns *= 2;
        else Rows *= 2;
        for (int y = 0; y < Rows; y++)
            for (int x = y < rows ? columns : 0; x < Columns; x++)
            {
                indices.Add((x, y), order.Count);
                order.Add((x, y));
            }
    }

    /// <summary>
    /// Gives a block back.
    /// </summary>
    public void Give((int X, int Y) block)
    {
        if (!indices.TryGetValue(block, out int i) || i >= next) throw new ArgumentException($"block {block} was not handed out");
        if (!free.Add(i)) throw new ArgumentException($"block {block} is free already");
    }

    /// <summary>
    /// The order in which the original's binary split packs equal square images into a square atlas of
    /// <paramref name="side"/> × <paramref name="side"/> of them: a free node larger than the image is split once across its
    /// longer leftover, the left or top part keeping exactly the image's width or height; the search is depth-first, first
    /// child first. For the 64 × 64 atlas: palettes 0..63 along the top row, then palette 64 at (0, 1) going down, palette
    /// 127 at (1, 1) going right, ... (animation-models.md §3.15 part 5, derived from the split rule).
    /// </summary>
    public static List<(int X, int Y)> PackingOrder(int side)
    {
        var result = new List<(int, int)>();
        // a node: a rectangle (x, y, w, h) in blocks; leaves are placed images or free rectangles
        var root = new Node(0, 0, side, side);
        while (Insert(root) is { } placed) result.Add(placed);
        return result;
    }

    sealed class Node(int x, int y, int w, int h)
    {
        public readonly int X = x, Y = y, W = w, H = h;
        public Node? A, B;
        public bool Used, Full;
    }

    // CTextureAtlas::InsertNode for a 1 × 1 image: split the node across its longer leftover, the first child keeps the
    // image's width (vertical cut) or height (horizontal cut)
    static (int, int)? Insert(Node n)
    {
        if (n.Full) return null;
        if (n.A is not null)
        {
            var r = Insert(n.A) ?? Insert(n.B!);
            // a subtree without room is not searched again (the result is the same, the search shorter)
            if (r is null) n.Full = true;
            return r;
        }
        if (n.Used || n.W < 1 || n.H < 1) return null;
        if (n.W == 1 && n.H == 1)
        {
            n.Used = true;
            return (n.X, n.Y);
        }
        int dw = n.W - 1, dh = n.H - 1;
        if (dw > dh)
        {
            n.A = new Node(n.X, n.Y, 1, n.H);
            n.B = new Node(n.X + 1, n.Y, n.W - 1, n.H);
        }
        else
        {
            n.A = new Node(n.X, n.Y, n.W, 1);
            n.B = new Node(n.X, n.Y + 1, n.W, n.H - 1);
        }
        return Insert(n.A);
    }
}

/// <summary>
/// The settlers' palette atlas (renderer.md §9; animation-models.md §3.15 part 5): an RGBA8 texture of 16 × 16 blocks, one
/// block per settler (row = slot, column = shade, column 0 the darkest), drawn when the settler is added and freed when it
/// goes. It starts at the original's 1024 × 1024 (4096 settlers) and doubles when more are alive at once; the shader takes its
/// size from the texture. Changes reach the GPU once per frame (<see cref="Flush"/>), the whole texture in one upload.
/// <para>The original's atlas does not grow: past 4096 palettes <c>CTextureAtlas::AddImage</c> S 004ee710 returns 0 and the
/// region lookup reads before its array [inferred].</para>
/// </summary>
public sealed class PaletteAtlas
{
    /// <summary>
    /// The atlas's side in texels at first (<c>CCharacterMgr::LoadFromXml</c> S 00695130).
    /// </summary>
    public const int Size = 1024;

    /// <summary>
    /// A palette's side in texels (<c>Palette256</c>, S 0050e4a0).
    /// </summary>
    public const int Block = 16;

    readonly Image image = Image.CreateEmpty(Size, Size, false, Image.Format.Rgba8);
    readonly PaletteBlocks blocks = new(Size / Block);
    bool dirty;

    public ImageTexture Texture { get; }

    public int Used => blocks.Used;
    public int Capacity => blocks.Capacity;

    public PaletteAtlas()
    {
        Texture = ImageTexture.CreateFromImage(image);
    }

    /// <summary>
    /// Places a palette (256 ARGB colours, row = slot) and returns its block; a full atlas grows first.
    /// </summary>
    public (int X, int Y) Add(uint[] palette)
    {
        if (blocks.Take() is not { } b)
        {
            blocks.Grow();
            // the texels drawn so far stay where they are, the new ones are transparent black as at the start
            image.Crop(blocks.Columns * Block, blocks.Rows * Block);
            b = blocks.Take()!.Value;
        }
        for (int row = 0; row < Block; row++)
            for (int col = 0; col < Block; col++)
            {
                uint c = palette[row * Block + col];
                image.SetPixel(b.X * Block + col, b.Y * Block + row,
                    Color.Color8((byte)(c >> 16), (byte)(c >> 8), (byte)c, (byte)(c >> 24)));
            }
        dirty = true;
        return b;
    }

    /// <summary>
    /// Frees a palette's block (its texels stay until the block is reused).
    /// </summary>
    public void Remove((int X, int Y) block) => blocks.Give(block);

    /// <summary>
    /// Uploads the atlas when palettes were added since the last call.
    /// </summary>
    public void Flush()
    {
        if (!dirty) return;
        dirty = false;
        // a grown atlas is a new texture behind the same resource, so the materials that hold it keep it
        if (Texture.GetHeight() != image.GetHeight() || Texture.GetWidth() != image.GetWidth()) Texture.SetImage(image);
        else Texture.Update(image);
    }
}
