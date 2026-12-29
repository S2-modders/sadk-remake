using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using Sadk.Formats.Container;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The form the remake's save files have on the disk: a save's plaintext (<see cref="SaveGame"/>) compressed with Brotli behind a
/// header of 20 bytes: <c>SADKPACK</c>, the form's version, the plaintext's length and its CRC-32 (little-endian). A file is
/// recognized by its first bytes, so its name does not matter, and a damaged one is refused rather than taken for a plaintext.
/// <para>
/// Saves written before 0.4.2 are the original's container (<see cref="SadkContainer"/>: LZSS over a window of 1 KB, then
/// scrambled) and load as before (<see cref="SaveGame.ReadPlain"/>). Brotli's window of 4 MB finds what repeats across the
/// map's grids, so the files are about a third of the container's.
/// </para>
/// </summary>
public static class PackedSave
{
    static ReadOnlySpan<byte> Magic => "SADKPACK"u8;

    const int Version = 1, HeaderBytes = 20;

    /// <summary>
    /// Brotli's quality: from 5 on it searches matches with hash chains, and more makes a save hardly smaller (6: 1 to 2 %, 9:
    /// 1 to 7 %) for up to three and a half times the time.
    /// </summary>
    const int Quality = 5;

    // the plaintext's room before the first byte is unpacked, at most this many times the packed bytes (a save unpacks to 9 to
    // 13 times its size); beyond it the room grows with what the file really holds, not with what its header claims
    const int FirstRoom = 16;

    /// <summary>
    /// Whether the bytes begin a file of this form.
    /// </summary>
    public static bool Is(ReadOnlySpan<byte> file) => file.StartsWith(Magic);

    /// <summary>
    /// Writes a plaintext in this form.
    /// </summary>
    public static void Write(Stream to, ReadOnlySpan<byte> plain)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        Magic.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], Version);
        BinaryPrimitives.WriteInt32LittleEndian(header[12..], plain.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], Crc32.Compute(plain));
        to.Write(header);
        using var brotli = new BrotliStream(to, new BrotliCompressionOptions { Quality = Quality }, leaveOpen: true);
        brotli.Write(plain);
    }

    /// <summary>
    /// The plaintext of a file of this form; a file of a newer version, a cut or a damaged one is refused
    /// (<see cref="InvalidDataException"/>).
    /// </summary>
    public static byte[] Read(ReadOnlySpan<byte> file)
    {
        if (!Is(file) || file.Length < HeaderBytes) throw new InvalidDataException("not a packed save");
        int version = BinaryPrimitives.ReadInt32LittleEndian(file[8..]);
        if (version != Version) throw new InvalidDataException($"a packed save of version {version}, this build reads version {Version}");
        int length = BinaryPrimitives.ReadInt32LittleEndian(file[12..]);
        uint crc = BinaryPrimitives.ReadUInt32LittleEndian(file[16..]);
        if (length < 0 || length > Array.MaxLength) throw new InvalidDataException($"a packed save said to unpack to {length} bytes");
        var packed = file[HeaderBytes..];
        var plain = new byte[Math.Min(Math.Max(length, 1), Math.Max(1L, (long)packed.Length * FirstRoom))];
        int written = 0;
        using var decoder = new BrotliDecoder();
        while (true)
        {
            var status = decoder.Decompress(packed, plain.AsSpan(written), out int read, out int got);
            packed = packed[read..];
            written += got;
            if (status == OperationStatus.Done) break;
            if (status != OperationStatus.DestinationTooSmall || plain.Length >= length)
                throw new InvalidDataException($"the packed save is damaged after {written} of {length} bytes");
            Array.Resize(ref plain, (int)Math.Min(length, plain.Length * 2L));
        }
        if (written != length) throw new InvalidDataException($"the packed save holds {written} bytes, not {length}");
        if (plain.Length != length) Array.Resize(ref plain, length);
        if (Crc32.Compute(plain) != crc) throw new InvalidDataException("the packed save is damaged: its checksum differs");
        return plain;
    }
}
