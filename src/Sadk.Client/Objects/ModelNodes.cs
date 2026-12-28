using Godot;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Formats.Gltf;
using Sadk.Presentation.Assets;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// A model of the file system as a Godot node, lit, shaded and hidden by the fog as the game's goods are: for the few things a mod
/// draws by hand (a hat on a figure's head by <see cref="Characters.ICharacterPlaces.TryAttachment"/>, a banner at a place). What stands on
/// the map by the hundred goes through the map objects (<c>graphics.xml &lt;LandscapeElement&gt;</c>) or the goods layer, which draw in batches.
/// </summary>
[ModApi(Since = "0.5")]
public static class ModelNodes
{
    /// <summary>
    /// The original's shader of the goods and tools (<c>item_shader.fx</c>), in <c>shaders/fx-map.xml</c>.
    /// </summary>
    const string Fx = Goods.ItemVisuals.Fx;

    /// <summary>
    /// The first of the models that is there as a node with the game's materials (cut out by its texture's alpha), or null, reported, when
    /// none can be drawn. A reference is an original's (<c>[data]\items\axe.KEX</c>) or a logical path (<c>lobby/avatars/hat.KEX</c>; a
    /// converted file is found by its stem). The node is the caller's: add it to a node of the match's renderer, free it when it is done.
    /// </summary>
    public static MeshInstance3D? Make(RenderContext render, params string[] references)
    {
        string wanted = string.Join(", ", references);
        var file = references.Select(r => render.Find(r, AssetKinds.Model)).FirstOrDefault(f => f is not null);
        try
        {
            if (file is null) return Miss("not found");
            if (render.Assets.Load<object>(file.Path, AssetKinds.Model) is not ModelAsset model) return Miss($"{file.Path} is no model");
            if (ShaderMap.Of(render).Find(Fx, null)?.ShaderFor(ObjectPass.Cutout) is not { } path) return Miss($"no shader for {Fx}");
            var shader = render.Assets.Load<Shader>(path, AssetKinds.Shader);
            // the first mesh with a picture: a file's other meshes are its markers
            foreach (var mesh in model.Data.Meshes)
            {
                if (!model.Meshes.TryGetValue(mesh.Name, out var shape)) continue;
                // a primitive without indices makes no surface
                var pictures = mesh.Primitives.Where(p => p.Indices.Length > 0).Select(p => p.Material?.Texture(SadkTextureUsage.DiffuseColor)?.Path).ToList();
                if (pictures.All(p => p is null)) continue;
                var node = new MeshInstance3D { Name = mesh.Name, Mesh = shape };
                for (int i = 0; i < pictures.Count && i < shape.GetSurfaceCount(); i++)
                {
                    if (pictures[i] is not { } picture || render.Texture(picture) is not { } texture) continue;
                    var material = new ShaderMaterial { Shader = shader };
                    material.SetShaderParameter("albedo_tex", texture);
                    material.SetShaderParameter("normal_scale", model.Data.Source?.UnitScale ?? 1f);
                    material.SetShaderParameter("receive_shadow", true);
                    node.SetSurfaceOverrideMaterial(i, material);
                }
                return node;
            }
            return Miss("no mesh with a picture");
        }
        catch (AssetLoadException e) { return Miss(e.Message); }

        MeshInstance3D? Miss(string why)
        {
            GD.PrintErr($"core.game: model {wanted}: {why}: not drawn");
            return null;
        }
    }
}
