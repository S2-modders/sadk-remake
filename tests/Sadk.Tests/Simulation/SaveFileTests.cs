using Sadk.Engine.Simulation;
using Sadk.Formats.Container;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The save files' names (<see cref="SaveGame.FileExtensionFor(SimulationCatalog)"/>): <c>.aav</c> for a match of the base game or of mods that
/// change only the presentation, the remake's extended <c>.aavx</c> when a mod of the match set changes the simulation
/// (<see cref="SimulationCatalog.ExtendedBy"/>); a save found by its name under either extension. The files' form: compressed,
/// readable under any name, a damaged one refused; the original's container, which the remake wrote before 0.4.2 (keyed as a
/// <c>.aav</c>, <see cref="SaveGame.ContainerName"/>), and a plaintext read as before.
/// </summary>
public sealed class SaveFileTests
{
    [Fact]
    public void ASimulationModMakesTheSaveExtended()
    {
        var baseGame = SimKit.Build(new[] { SimKit.CoreGame }, matchSet: new[] { ("core.game", "0.1.0") });
        Assert.Empty(baseGame.ExtendedBy);
        Assert.Equal(".aav", SaveGame.FileExtensionFor(baseGame));

        // the match set lists only the mods that change the simulation (ModSet.MatchSet); a presentation mod is not in it
        var modded = SimKit.Build(new[] { SimKit.CoreGame, SimulationSource.Of("fleet") },
            matchSet: new[] { ("core.game", "0.1.0"), ("fleet", "1.0.0") });
        Assert.Equal(new[] { "fleet" }, modded.ExtendedBy);
        Assert.Equal(".aavx", SaveGame.FileExtensionFor(modded));

        // a catalog without a mod set (tests, tools) has no match set
        Assert.Empty(SimKit.Catalog(SimKit.CoreGame).ExtendedBy);
    }

    [Fact]
    public void ASaveOfTheOriginalsContainerReadsUnderAnyName()
    {
        Assert.Equal("Spiel.aav", SaveGame.ContainerName(Path.Combine("x", "Spiel.aavx")));
        Assert.Equal("Spiel.aav", SaveGame.ContainerName("Spiel.aav"));
        Assert.Equal("map.s2m", SaveGame.ContainerName("map.s2m"));
        var folder = Folder();
        try
        {
            // as the original and the remake before 0.4.2 wrote it, then renamed; and a plaintext
            var plain = Grid(5_000);
            foreach (var name in new[] { "eins.aav", "zwei.aavx" })
            {
                File.WriteAllBytes(Path.Combine(folder, name), SadkContainer.Encrypt(plain, "Spiel.aav"));
                Assert.Equal(plain, SaveGame.ReadPlain(Path.Combine(folder, name)));
            }
            File.WriteAllBytes(Path.Combine(folder, "C02.sav"), plain);
            Assert.Equal(plain, SaveGame.ReadPlain(Path.Combine(folder, "C02.sav")));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4_096)]
    [InlineData(1_000_003)]
    public void ASaveIsWrittenCompressedAndReadsUnderAnyName(int length)
    {
        var folder = Folder();
        try
        {
            var plain = Grid(length);
            var path = Path.Combine(folder, "eins.aav");
            SaveGame.WriteFile(path, plain);
            Assert.False(File.Exists(path + ".tmp"));
            File.Move(path, Path.Combine(folder, "zwei.aavx"));
            Assert.Equal(plain, SaveGame.ReadPlain(Path.Combine(folder, "zwei.aavx")));
            if (length > 1_000_000)
                Assert.True(new FileInfo(Path.Combine(folder, "zwei.aavx")).Length < SadkContainer.Encrypt(plain, "eins.aav").Length / 2);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void APlaintextThatShrinksFarMoreThanASaveReadsBack()
    {
        // the room for the plaintext starts at a multiple of the packed bytes and grows from there
        var plain = new byte[5_000_000];
        plain[^1] = 7;
        var packed = Packed(plain);
        Assert.True(packed.Length < 1_000);
        Assert.Equal(plain, PackedSave.Read(packed));
    }

    [Fact]
    public void ADamagedPackedSaveIsRefused()
    {
        var plain = Grid(200_000);
        var good = Packed(plain);
        Assert.Equal(plain, PackedSave.Read(good));
        void Refused(byte[] file) => Assert.Throws<InvalidDataException>(() => PackedSave.Read(file));

        // cut anywhere, the header included
        foreach (int n in new[] { 8, 19, 20, 21, good.Length / 2, good.Length - 1 }) Refused(good[..n]);
        // any byte changed: the version, the length, the checksum, the data
        var random = new Random(5);
        for (int i = 0; i < 300; i++)
        {
            var bad = good.ToArray();
            int at = i < 12 ? 8 + i : random.Next(20, bad.Length);
            bad[at] ^= (byte)(1 << random.Next(8));
            byte[]? read = null;
            try { read = PackedSave.Read(bad); } catch (InvalidDataException) { }
            // the stream's last bits may be padding: then the plaintext is the good one
            Assert.True(read is null || (at >= 20 && read.AsSpan().SequenceEqual(plain)), $"byte {at} changed");
        }
    }

    [Fact]
    public void AFalseLengthIsRefusedBeforeItsRoomIsMade()
    {
        var file = Packed(Grid(10_000));
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(12), 2_000_000_000);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<InvalidDataException>(() => PackedSave.Read(file));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 2_000_000);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(12), -1);
        Assert.Throws<InvalidDataException>(() => PackedSave.Read(file));
    }

    static byte[] Packed(byte[] plain)
    {
        using var to = new MemoryStream();
        PackedSave.Write(to, plain);
        return to.ToArray();
    }

    // like a map's grids: 4-byte cells, a few values in rows that repeat further apart than the container's window of 1 KB
    static byte[] Grid(int length)
    {
        var row = new byte[4_096];
        var random = new Random(3);
        for (int i = 0; i < row.Length; i += 4) row[i] = (byte)random.Next(40);
        var plain = new byte[length];
        for (int i = 0; i < length; i++) plain[i] = row[i % row.Length];
        for (int i = 0; i < length; i += 997) plain[i] = (byte)random.Next(256);
        return plain;
    }

    [Fact]
    public void ASaveIsFoundByItsNameUnderEitherExtension()
    {
        var folder = Folder();
        try
        {
            File.WriteAllText(Path.Combine(folder, "a.aav"), "");
            File.WriteAllText(Path.Combine(folder, "b.aavx"), "");
            File.WriteAllText(Path.Combine(folder, "c.aav"), "");
            File.WriteAllText(Path.Combine(folder, "c.aavx"), "");
            File.SetLastWriteTimeUtc(Path.Combine(folder, "c.aav"), new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));
            File.WriteAllText(Path.Combine(folder, "d.sav"), "");
            Assert.Equal(new[] { "a", "b", "c" }, SaveGame.Names(folder).OrderBy(n => n));
            Assert.Equal(Path.Combine(folder, "b.aavx"), SaveGame.Find(folder, "b"));
            // both: the newer
            Assert.Equal(Path.Combine(folder, "c.aavx"), SaveGame.Find(folder, "c"));
            Assert.Null(SaveGame.Find(folder, "d"));
            SaveGame.Delete(folder, "c");
            Assert.Null(SaveGame.Find(folder, "c"));
            Assert.True(SaveGame.IsSaveFile("x.AAVX"));
            Assert.False(SaveGame.IsSaveFile("x.sav"));
        }
        finally { Directory.Delete(folder, true); }
    }

    static string Folder()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "savefile-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }
}
