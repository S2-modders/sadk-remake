using Sadk.Engine.Assets;
using Sadk.Formats.Images.Materials;
using Sadk.Formats.Install;
using Sadk.Formats.Settings;

namespace Sadk.Convert.Jobs;

/// <summary>
/// Generates the material maps of a texture of the game's world (docs/remake/renderer.md §25 item 5;
/// <see cref="MaterialMaps"/>): beside the converted texture a normal map (<c>.normal.dds</c>, BC5), a roughness and
/// occlusion map (<c>.surface.dds</c>, BC5) and, for a tiling texture, a height map (<c>.height.dds</c>, BC4). The
/// renderer reads them under its light model Godot. The texture itself stays the texture job's: this job only depends
/// on it, so a changed texture makes its maps again.
/// <para>
/// Which textures get maps:
/// </para>
/// <list type="bullet">
/// <item><description><b>Tiling</b>: the pictures the settings bind as a ground pattern's texture
/// (<c>terrain_static_data.xml</c>) and as the streets' and crossings' textures (<c>graphics.xml</c>).</description></item>
/// <item><description><b>Not tiling</b>: the textures of the buildings, the map objects, the animals, the ships, the items
/// and the characters (<see cref="Folders"/>), less the buildings' light maps (the second texture of a building's
/// model, <c>&lt;name&gt;_L.dds</c> in the shipped data), the colour-index maps and whatever the settings bind as a normal
/// map.</description></item>
/// </list>
/// The interface's pictures, the water's frames, the transition masks, the sky and the lobby get none.
/// </summary>
sealed class MaterialJob : ConversionJob
{
    public static readonly IJobFactory Factory = new MaterialFactory();

    /// <summary>The folders whose textures are surfaces of the world's models.</summary>
    static readonly string[] Folders =
    {
        "game/buildings/", "game/map/objects/", "game/animals/", "game/ships/", "game/items/", "game/character/",
    };

    sealed class MaterialFactory : IJobFactory
    {
        public IEnumerable<ConversionJob> Claim(Installation install, ISet<string> unclaimed)
        {
            var normalMaps = TextureJob.NormalMaps(install);
            var tiling = Tiling(install);
            foreach (var file in install.Files)
            {
                string path = file.Path;
                if (!PerFileFactory.HasExtension(path, ".dds") || normalMaps.ContainsKey(path)) continue;
                bool tiles = tiling.Contains(path);
                if (!tiles && !IsModelTexture(path)) continue;
                yield return new MaterialJob(path, tiles) { Weight = file.Size * 4 };
            }
        }
    }

    static bool IsModelTexture(string path) =>
        Folders.Any(f => path.StartsWith(f, StringComparison.OrdinalIgnoreCase))
        && !TextureRules.IsColourIndexMap(path)
        && !Path.GetFileNameWithoutExtension(path).EndsWith("_L", StringComparison.OrdinalIgnoreCase);

    // the pictures the settings bind as a ground pattern's or a street's texture, by logical path
    static HashSet<string> Tiling(Installation install)
    {
        var settings = GameSettings.Load(name =>
            TextureJob.NormalMapSettings.Contains(name) && install.Get("game/settings/" + name) is { } f
                ? GameSettings.ParseXml(install.Read(f.Path)) : null);
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? reference)
        {
            if (reference is null) return;
            var file = OriginalReference.Readings(reference)
                .Select(p => install.Get(OriginalReference.DataFolder + "/" + p)).FirstOrDefault(f => f is not null);
            if (file is not null) found.Add(file.Path);
        }
        foreach (var pattern in settings.Patterns) Add(pattern.Texture);
        if (settings.Street is { } street)
            foreach (var texture in new[] { street.Texture0, street.Texture1, street.CrossingTexture0, street.CrossingTexture1 })
                Add(texture);
        return found;
    }

    readonly bool tiling;

    MaterialJob(string path, bool tiling) : base((tiling ? "material(tiling):" : "material:") + path, Array.Empty<string>())
    {
        this.tiling = tiling;
        Dependencies = new[] { path };
    }

    public override string Kind => "material";

    public override void Run(ConversionContext ctx)
    {
        string path = Dependencies[0];
        if (MaterialMaps.Generate(ctx.Read(path), tiling) is not { } maps)
        {
            ctx.Report.Tally("material maps", "none (no DDS, a cube map or smaller than 64 texels)");
            return;
        }
        ctx.Write(this, MaterialMaps.PathOf(path, MaterialMaps.NormalSuffix), maps.Normal);
        ctx.Write(this, MaterialMaps.PathOf(path, MaterialMaps.SurfaceSuffix), maps.Surface);
        if (maps.Height is { } height) ctx.Write(this, MaterialMaps.PathOf(path, MaterialMaps.HeightSuffix), height);
        ctx.Report.Tally("material maps", tiling ? "tiling (normal, surface, height)" : "model (normal, surface)");
    }
}
