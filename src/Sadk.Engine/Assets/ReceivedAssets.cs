using System.IO.Compression;
using Sadk.Engine.Mods;

namespace Sadk.Engine.Assets;

/// <summary>
/// Where the maps and mods a host sent are kept (docs/remake/multiplayer.md §4, mods.md §4): maps in the user folder's
/// <c>maps-received/</c> as <c>&lt;name&gt;-&lt;hash&gt;.sadkmap</c>, seen by the game as <c>maps/received/…</c> through a layer of their own
/// (<see cref="MountMaps"/>); mods in the game folder's <c>mods/received/&lt;id&gt;-&lt;version&gt;-&lt;hash&gt;/</c>, which the mod catalog lists
/// apart from the player's own (<see cref="ModOrigin.Received"/>). A later match that needs the same map or mod finds it there and
/// fetches nothing. Each file is written beside its place first and moved there whole, so a broken write leaves nothing half.
/// </summary>
public static class ReceivedAssets
{
    /// <summary>
    /// The layer's name in the file system.
    /// </summary>
    public const string LayerName = "received:maps";

    /// <summary>
    /// The folder of the logical paths of received maps.
    /// </summary>
    public const string MapsPrefix = "maps/received/";

    /// <summary>
    /// The digits of a content hash in a file or folder name.
    /// </summary>
    public const int HashDigits = 16;

    /// <summary>
    /// <c>&lt;user data&gt;/maps-received</c>.
    /// </summary>
    public static string MapsFolder => Path.Combine(Sadk.Engine.UserData.Root, "maps-received");

    /// <summary>
    /// <c>&lt;mods folder&gt;/received</c>.
    /// </summary>
    public static string ModsFolder(string modsFolder) => Path.Combine(modsFolder, "received");

    /// <summary>
    /// Mounts the received maps as a layer, or mounts it again so that it lists the folder as it is now.
    /// </summary>
    public static void MountMaps(VirtualFileSystem vfs, string? folder = null)
    {
        if (vfs.Layers.FirstOrDefault(l => l.Name == LayerName) is { } old) vfs.Unmount(old);
        folder ??= MapsFolder;
        if (Directory.Exists(folder)) vfs.Mount(new ReceivedMapsLayer(folder));
    }

    /// <summary>
    /// Keeps a map package a host sent; returns its logical path (<see cref="MapsPrefix"/>).
    /// </summary>
    /// <param name="package">the <c>.sadkmap</c>'s bytes</param>
    /// <param name="name">the map's name, as the host has it</param>
    /// <param name="contentHash">its content hash (<c>MapRef.ContentHash</c>), of which the name takes the first digits</param>
    /// <param name="folder">the folder; <see cref="MapsFolder"/> without one</param>
    public static string StoreMap(byte[] package, string name, string contentHash, string? folder = null)
    {
        folder ??= MapsFolder;
        Directory.CreateDirectory(folder);
        var file = $"{SafeName(name)}-{Short(contentHash)}{AssetKinds.Map.Extensions[0]}";
        var path = ChildOf(folder, file);
        File.WriteAllBytes(path + ".tmp", package);
        File.Move(path + ".tmp", path, overwrite: true);
        // what the host sent is the map it announced, or it is not kept (the transfer's own hash is the host's word too)
        if (contentHash.Length > 0)
        {
            string? real;
            using (var vfs = new VirtualFileSystem())
            {
                MountMaps(vfs, folder);
                try { real = Sadk.Engine.Simulation.MatchMaps.HashOf(vfs, MapsPrefix + file); }
                catch (Exception e) when (e is InvalidDataException or IOException or ArgumentException or System.Xml.XmlException or FormatException or OverflowException) { real = null; }
            }
            if (real is null || !real.StartsWith(Short(contentHash), StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(path);
                throw new InvalidDataException($"the host sent another map than the one it announced for {name}");
            }
        }
        return MapsPrefix + file;
    }

    /// <summary>
    /// Keeps a mod a host sent as the zip <see cref="ModPack.Pack"/> makes, unpacked into its own folder below
    /// <paramref name="receivedFolder"/>; returns the folder. The zip's manifest must name the id and version asked for.
    /// </summary>
    /// <exception cref="InvalidDataException">the zip is no mod of that id and version, names a file outside its folder, or the
    /// hash is no hash (<see cref="IsHash"/>)</exception>
    public static string StoreMod(byte[] zip, string id, string version, string contentHash, string receivedFolder)
    {
        if (!ModManifest.IsValidId(id)) throw new InvalidDataException($"\"{id}\" is no mod id");
        var target = ChildOf(receivedFolder, $"{id}-{SafeName(version)}-{Short(contentHash)}");
        var temp = target + ".part-" + Environment.ProcessId;
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        Directory.CreateDirectory(temp);
        try
        {
            using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                var root = Path.GetFullPath(temp) + Path.DirectorySeparatorChar;
                foreach (var entry in archive.Entries)
                {
                    var to = Path.GetFullPath(Path.Combine(temp, entry.FullName));
                    if (!to.StartsWith(root, StringComparison.Ordinal)) throw new InvalidDataException($"{id}: the entry {entry.FullName} lies outside the mod");
                    if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(to); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    entry.ExtractToFile(to, overwrite: true);
                }
            }
            var manifestFile = Path.Combine(temp, "mod.xml");
            if (!File.Exists(manifestFile)) throw new InvalidDataException($"{id}: no mod.xml");
            var manifest = ModManifest.Parse(File.ReadAllText(manifestFile), manifestFile);
            if (manifest.Id != id || manifest.Version.ToString() != version)
                throw new InvalidDataException($"the host sent {manifest.Id} {manifest.Version} for {id} {version}");
            // and the content it announced (the transfer's own hash is the host's word too)
            if (contentHash.Length > 0)
            {
                var sent = new ModSource { Manifest = manifest, Origin = ModOrigin.Received, Location = temp };
                if (!sent.ContentHash.StartsWith(Short(contentHash), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"the host sent other files than the ones it announced for {id} {version}");
            }
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            Directory.Move(temp, target);
            return target;
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        }
    }

    /// <summary>
    /// Whether a text from another machine can be a content hash: letters and digits only (the hashes are hexadecimal; a save's
    /// map may have none). A host names the hash of what it sends, and the hash becomes part of a file or folder name.
    /// </summary>
    public static bool IsHash(string? hash) => hash is not null && hash.Length <= 128 && hash.All(char.IsAsciiLetterOrDigit);

    static string Short(string hash) =>
        !IsHash(hash) ? throw new InvalidDataException("the content hash is no hash")
        : hash.Length > HashDigits ? hash[..HashDigits] : hash;

    // the path of a file or folder directly inside a folder: a name that leads anywhere else is refused
    static string ChildOf(string folder, string name)
    {
        var root = Path.GetFullPath(folder);
        var path = Path.GetFullPath(Path.Combine(root, name));
        if (Path.GetDirectoryName(path) != root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) || Path.GetFileName(path) != name)
            throw new InvalidDataException($"\"{name}\" is no name inside {folder}");
        return path;
    }

    // a name as a file name: what no file system takes becomes _
    static string SafeName(string name)
    {
        var chars = name.Trim().Select(c => c is '*' or '/' or ':' or '<' or '>' or '?' or '\\' or '"' or '|' || char.IsControl(c) ? '_' : c).ToArray();
        var safe = new string(chars).TrimEnd('.', ' ');
        return safe.Length == 0 ? "map" : safe;
    }

    /// <summary>
    /// The received maps' folder as a layer: its <c>*.sadkmap</c> files under <see cref="MapsPrefix"/>.
    /// </summary>
    sealed class ReceivedMapsLayer : VfsLayer
    {
        readonly string root;

        public ReceivedMapsLayer(string root) : base(LayerName)
        {
            this.root = Path.GetFullPath(root);
            foreach (var f in Directory.EnumerateFiles(this.root, "*" + AssetKinds.Map.Extensions[0], SearchOption.TopDirectoryOnly)
                         .OrderBy(f => f, StringComparer.Ordinal))
            {
                var info = new FileInfo(f);
                Add(MapsPrefix + info.Name, info.Length, info.LastWriteTimeUtc);
            }
        }

        public override Stream Open(VfsEntry entry) => File.OpenRead(Path.Combine(root, Path.GetFileName(entry.Path)));

        public override byte[] ReadAllBytes(VfsEntry entry) => File.ReadAllBytes(Path.Combine(root, Path.GetFileName(entry.Path)));
    }
}
