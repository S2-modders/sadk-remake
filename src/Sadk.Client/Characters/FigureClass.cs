using System.Runtime.InteropServices;
using Core.Game.Rendering.Avatars;
using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Engine;
using Sadk.Formats.Gltf;
using Sadk.Formats.Settings;
using Matrix = System.Numerics.Matrix4x4;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// The render class of the settlers <c>visuals/settlers.xml</c> gives a model of their own (<see cref="CharacterFamily.Figure"/>,
/// <see cref="SettlerLooks"/>; the remake's own: the original shows the figures of <c>game/npc</c> only as speaking heads): a type is the
/// settler good's key with the name of the good in its hand (<see cref="TypeOf"/>). A named figure's meshes play the settlers' animations; its
/// skeleton has their 46 bones by name.
/// <list type="bullet">
/// <item>Most have the settlers' rest pose too, but for a quarter turn of the whole: their vertices are taken over into the settlers'
/// skeleton (<see cref="FigureModels.Rebind"/>), so they share its baked animations.</item>
/// <item>One whose bones have other lengths (the women, a few of the men) gets the settlers' animations baked on its own bones
/// (<see cref="FigureModels"/>), only the clips the good in its hand needs, which keeps that texture small.</item>
/// </list>
/// An animal's visual is the animal family's, its standing and walking clips under the settlers' names. Picked, put on the ground and prepared as
/// the settlers are.
/// </summary>
[ModApi(Since = "0.5")]
public class CoreGameFigureClass : CharacterClass
{
    /// <summary>
    /// The type of a settler good drawn by its entry, holding a good (its name; empty for none).
    /// </summary>
    public static string TypeOf(string good, string? tool) => $"{good}|{tool}";

    /// <inheritdoc/>
    public override CharacterPick Pick => CharacterPick.Sphere;

    /// <inheritdoc/>
    public override CharacterVisual? Resolve(CharacterLibrary library, string type)
    {
        int bar = type.LastIndexOf('|');
        string good = bar < 0 ? type : type[..bar], tool = bar < 0 ? "" : type[(bar + 1)..];
        var looks = SettlerLooks.Of(library.Context);
        foreach (var p in looks.Problems) library.Report(p);
        if (looks.Of(good) is not { HasModel: true } entry)
        {
            library.Report($"settler {good}: {SettlerLooks.Path} has no model for it: not drawn");
            return null;
        }
        return entry.Animal.Length > 0 ? FigureModels.AsAnimal(library, entry, type) : FigureModels.AsNpc(library, entry, type, tool);
    }
}

/// <summary>
/// The models of the settlers <c>visuals/settlers.xml</c> draws its own way (<see cref="CoreGameFigureClass"/>).
/// </summary>
public static class FigureModels
{
    /// <summary>
    /// How far a bone's rest offset may be from the settlers' for a figure to play from their baked animations, in model units.
    /// </summary>
    const float SameBone = 0.002f;

    // the slot of a strike, whose clip is chosen by the good in the hand
    const string StrikeSlot = "WorkLoop0";

    // the root bone, whose keys carry the whole figure's way up and down: they are scaled to the figure's own legs
    const string Root = "Bip01";

    const string Effect = "skin_color_mesh.fx";

    // ── an animal among the settlers ────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The visual of a settler drawn as an animal of <c>animals.xml</c>.
    /// </summary>
    public static CharacterVisual? AsAnimal(CharacterLibrary library, SettlerLook entry, string type)
    {
        if (library.ResolveAnimal(entry.Animal) is not { } animal) return null;
        var clips = new AnimationList();
        // the animals' slots (Stand1, Stand2, Walk, Dying) under the settlers' names; it has no clip for the rest and stands
        foreach (var (slot, own) in new[] { ("Stand", "Stand1"), ("Walk", "Walk"), ("Hit", "Dying") })
            if (animal.Animations.Find(own) is { } clip) clips.Add(clip with { Name = slot });
        var look = entry.Scale == 1f ? animal.Look : animal.Look.WithScale(animal.Look.Scale * entry.Scale);
        return new CharacterVisual { Family = CharacterFamily.Figure, Type = type, Look = look, Animations = clips, Slots = CharacterSettings.SettlerSlots };
    }

    // ── a figure of game/npc ────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The visual of a settler drawn as a named figure of <c>game/npc</c>, holding a good.
    /// </summary>
    public static CharacterVisual? AsNpc(CharacterLibrary library, SettlerLook entry, string type, string tool)
    {
        var settings = library.Settings;
        if (AvatarModels.Of(library.Context).Load(entry.Npc) is not { Parts.Count: > 0 } avatar)
        {
            library.Report($"settler {entry.Good}: no game/npc/{entry.Npc}.xml that can be drawn");
            return null;
        }
        if (settings.Models.Count == 0 || library.Skeleton(settings.Models[0], settings.SettlerAnimations.Files) is not { } settlers) return null;
        bool shared = SameBones(avatar.Skeleton, settlers.Baked.Skeleton);
        var animations = AnimationsOf(settings.SettlerAnimations, tool, entry.Strike);
        var skeleton = shared ? settlers : OwnSkeleton(library, avatar.Skeleton, settlers.Baked.Skeleton, animations, tool);
        var data = Merge(avatar, skeleton.Baked, shared);
        if (library.LookOf($"figure|{type}", skeleton, data, avatar.Scale * entry.Scale, Effect, ObjectPass.Opaque, (shader, surface) =>
            {
                // the settlers' shader reads the part's own 16 x 16 palette where a settler's lies in the atlas: a character without a
                // palette of its own has block 0, 0
                var material = new ShaderMaterial { Shader = shader };
                material.SetShaderParameter("index_tex", avatar.Parts[surface].Material.GetShaderParameter("index_tex"));
                material.SetShaderParameter("palette_tex", avatar.Parts[surface].Material.GetShaderParameter("palette_tex"));
                return material;
            }) is not { } look) return null;
        return new CharacterVisual
        {
            Family = CharacterFamily.Figure, Type = type, Look = look, Animations = animations, Slots = CharacterSettings.SettlerSlots,
            Link = settings.Settlers.Count > 0 ? settings.Settlers[0].Link : null,
        };
    }

    /// <summary>
    /// The settlers' clips. For an item no soldier strikes with, those of the soldier whose weapon it is held as come first, under this
    /// item's names, and the first of a name decides: the figure stands, walks and strikes with it as he does, where a settler has it over
    /// his shoulder. A soldier's own way to stand has the name of his kind (<c>StandHalberd0</c>).
    /// </summary>
    public static AnimationList AnimationsOf(AnimationList settlers, string tool, string strike)
    {
        if (strike.Length == 0 || tool.Length == 0 || settlers.Find(StrikeSlot, tool) is not null) return settlers;
        var own = new AnimationList();
        foreach (string slot in CharacterSettings.SettlerSlots)
            if ((settlers.Find(slot, strike) ?? settlers.Find(slot, $"{strike}0")) is { } clip) own.Add(clip with { Name = slot + tool });
        foreach (var a in settlers.Animations) own.Add(a);
        own.RandomGroups.AddRange(settlers.RandomGroups);
        return own;
    }

    static bool SameBones(SadkSkeleton a, SadkSkeleton b)
    {
        foreach (var bone in a.Bones)
        {
            int other = b.FindBone(bone.Name);
            if (other < 0 || (bone.Translation - b.Bones[other].Translation).Length() > SameBone) return false;
        }
        return true;
    }

    // the settlers' clips on the figure's own bones: every key's turn as it is, every bone's offset the figure's own, the root's way
    // scaled by the height of its hips
    static CharacterSkeleton OwnSkeleton(CharacterLibrary library, SadkSkeleton own, SadkSkeleton settlers, AnimationList animations, string tool)
    {
        var baked = new BakedSkeleton(own);
        float hips = Height(own) / Math.Max(0.01f, Height(settlers));
        foreach (var file in ClipsFor(animations, tool))
            if (library.LoadModel(file) is { } model) baked.Add(file, model.Data.Animations.Select(a => Refit(a, hips)).ToList());
        foreach (var line in baked.Log) library.Report($"{own.Name}: {line}");
        return CharacterLibrary.Upload(own.Name, baked);

        static float Height(SadkSkeleton s) => s.FindBone(Root) is >= 0 and var b ? s.Bones[b].Translation.Length() : 1f;
    }

    // the clips a figure with the tool plays: each slot's default and those of its tool
    static IEnumerable<string> ClipsFor(AnimationList animations, string tool) => CharacterSettings.SettlerSlots
        .SelectMany(slot => new[] { animations.Find(slot), tool.Length > 0 ? animations.Find(slot, tool) : null })
        .OfType<CharacterAnimation>().Select(a => a.File).Distinct(StringComparer.OrdinalIgnoreCase);

    static SadkAnimation Refit(SadkAnimation clip, float hips)
    {
        var fitted = new SadkAnimation { Name = clip.Name, ExportName = clip.ExportName, Length = clip.Length, KeyCount = clip.KeyCount };
        foreach (var track in clip.Tracks)
            fitted.Tracks.Add(new SadkTrack
            {
                Bone = track.Bone, Rotations = track.Rotations,
                Translations = track.Bone == Root ? track.Translations?.Select(t => t * hips).ToArray() : null,
            });
        return fitted;
    }

    // the figure's parts as one mesh, a surface each, its bones by their index in the skeleton it is drawn with; with rebind the vertices are
    // taken over from the figure's skeleton into that one's rest pose
    static CharacterMeshData Merge(AvatarModel avatar, BakedSkeleton skeleton, bool rebind)
    {
        var positions = new List<System.Numerics.Vector3>();
        var normals = new List<System.Numerics.Vector3>();
        var uv = new List<System.Numerics.Vector2>();
        var bones = new List<byte>();
        var weights = new List<float>();
        var surfaces = new List<CharacterSurface>();
        foreach (var part in avatar.Parts)
        {
            // the bind's bone in the skeleton, and the matrix that takes a vertex of it over
            var target = new int[part.Skin.GetBindCount()];
            var turn = new Matrix[target.Length];
            for (int i = 0; i < target.Length; i++)
            {
                var bone = avatar.Skeleton.Bones[part.Skin.GetBindBone(i)];
                target[i] = Math.Max(0, skeleton.Skeleton.FindBone(bone.Name));
                turn[i] = rebind ? Rebind(bone, skeleton.Skeleton.Bones[target[i]]) : Matrix.Identity;
            }
            var a = part.Mesh.SurfaceGetArrays(0);
            var p = MemoryMarshal.Cast<Vector3, System.Numerics.Vector3>(a[(int)Mesh.ArrayType.Vertex].AsVector3Array());
            var n = MemoryMarshal.Cast<Vector3, System.Numerics.Vector3>(a[(int)Mesh.ArrayType.Normal].AsVector3Array());
            var t = MemoryMarshal.Cast<Vector2, System.Numerics.Vector2>(a[(int)Mesh.ArrayType.TexUV].AsVector2Array());
            var b = a[(int)Mesh.ArrayType.Bones].AsInt32Array();
            var w = a[(int)Mesh.ArrayType.Weights].AsFloat32Array();
            int first = positions.Count, per = b.Length / Math.Max(1, p.Length);
            for (int v = 0; v < p.Length; v++)
            {
                var m = new Matrix();
                for (int k = 0; k < 4; k++)
                {
                    float weight = k < per ? w[v * per + k] : 0f;
                    int bind = k < per ? b[v * per + k] : 0;
                    bones.Add((byte)target[bind]);
                    weights.Add(weight);
                    m += turn[bind] * weight;
                }
                positions.Add(System.Numerics.Vector3.Transform(p[v], m));
                normals.Add(System.Numerics.Vector3.Normalize(System.Numerics.Vector3.TransformNormal(n[v], m)));
                uv.Add(t[v]);
            }
            surfaces.Add(new CharacterSurface(a[(int)Mesh.ArrayType.Index].AsInt32Array().Select(i => i + first).ToArray(), null));
        }
        return new CharacterMeshData
        {
            Name = avatar.Name, Positions = positions.ToArray(), Normals = normals.ToArray(), Uv = uv.ToArray(), Bones = bones.ToArray(),
            Weights = weights.ToArray(), Surfaces = surfaces,
            Bounds = (positions.Aggregate(System.Numerics.Vector3.Min), positions.Aggregate(System.Numerics.Vector3.Max)),
        };
    }

    /// <summary>
    /// What takes a vertex bound to one skeleton's bone over to another's: both are turned by the same world matrix afterwards, so
    /// <c>v' · bind' = v · bind</c>.
    /// </summary>
    public static Matrix Rebind(SadkBone from, SadkBone to) => Matrix.Invert(to.InverseBind, out var back) ? from.InverseBind * back : Matrix.Identity;
}
