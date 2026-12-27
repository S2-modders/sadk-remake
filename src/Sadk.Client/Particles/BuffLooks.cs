using System.Xml.Linq;
using Core.Game.Navy;
using Core.Game.Sacrifices;
using Core.Game.Settlers.Kernels;
using Sadk.Engine;

namespace Core.Game.Rendering.Particles;

/// <summary>
/// How a buff shows (<c>visuals/buffs.xml</c>, <see cref="BuffLooks"/>): the particle effect it plays and where.
/// </summary>
/// <param name="Buff">the buff's name (a settler's, a ship's or a building's; a mod's own), empty for the default look</param>
[ModApi(Since = "0.4.1")]
public sealed record BuffLook(string Buff)
{
    /// <summary>
    /// The particle effect; empty: nothing shows.
    /// </summary>
    public string Effect { get; init; } = "";

    /// <summary>
    /// The bone the effect stands on and turns with; null: the figure's or the ship's own place and turn.
    /// </summary>
    public string? Bone { get; init; }

    /// <summary>
    /// It emits only while the figure walks or the ship is under way.
    /// </summary>
    public bool WhileMoving { get; init; }
}

/// <summary>
/// core.game's <c>visuals/buffs.xml</c> (docs/remake/renderer.md §16.1), a presentation document: the look of every buff by its
/// name, the look of one without, and the ships' wake.
/// <code><![CDATA[
/// <BuffLooks>
///   <Look buff="settlers.buff.soldierDamage" effect="SoldierDamage" bone="Bip01 R Hand"/>
///   <Look buff="navy.buff.speedUp" effect="ShipSpeedUp" whileMoving="true"/>
///   <Wake effect="ShipFX"/>
/// </BuffLooks>
/// ]]></code>
/// A <c>&lt;Look&gt;</c> of a name already read replaces it (a mod's patch over the base game's).
/// </summary>
[ModApi(Since = "0.4.1")]
public sealed class BuffLooks
{
    /// <summary>
    /// The document's logical path.
    /// </summary>
    public const string Path = "visuals/buffs.xml";

    readonly Dictionary<string, BuffLook> byBuff = new(StringComparer.Ordinal);

    BuffLooks() { }

    /// <summary>
    /// The original's effects, in code: a soldier's four (<c>CharacterSoldier::Update</c> S 006c7f80, placed by
    /// <c>UpdateAttachedItem</c> S 006c7b50 on the bones its constructor S 006c7d90 looks up) and a ship's
    /// (<c>Ship::UpdateVisuals</c> S 006a5cc0). The base game's document says the same; a world without the document (a test, a
    /// tool) shows these.
    /// </summary>
    public static BuffLooks Original { get; } = OriginalLooks();

    static BuffLooks OriginalLooks()
    {
        var l = new BuffLooks { Wake = "ShipFX" };
        foreach (var look in new BuffLook[]
        {
            new(SettlerBuffNames.SoldierDamage) { Effect = "SoldierDamage", Bone = "Bip01 R Hand" },
            new(SettlerBuffNames.SoldierDefense) { Effect = "SoldierDefense" },
            new(SettlerBuffNames.BlindSoldier) { Effect = "BlindSoldier", Bone = "Bip01 Head" },
            new(SettlerBuffNames.ArcherSpeed) { Effect = "ArcherSpeed" },
            new(ShipBuffNames.SpeedUp) { Effect = "ShipSpeedUp", WhileMoving = true },
            new(ShipBuffNames.SpeedDown) { Effect = "ShipSpeedDown", WhileMoving = true },
        }) l.byBuff[look.Buff] = look;
        return l;
    }

    /// <summary>
    /// The looks by the buffs' names.
    /// </summary>
    public IReadOnlyDictionary<string, BuffLook> ByBuff => byBuff;

    /// <summary>
    /// The look of a settler's or a ship's buff the document has no look for; null: it shows nothing.
    /// </summary>
    public BuffLook? Default { get; private set; }

    /// <summary>
    /// The effect of a ship under way; empty: none.
    /// </summary>
    public string Wake { get; private set; } = "";

    /// <summary>
    /// What the document lacks or gets wrong, in the game's log too.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The document of a render context, parsed once for every map it shows.
    /// </summary>
    public static BuffLooks Of(Sadk.Presentation.Rendering.RenderContext rc) => rc.Shared(() =>
    {
        var l = Parse(rc.Document(Path), LookNames.Of(rc));
        rc.LogProblems(l.Problems);
        return l;
    });

    /// <summary>
    /// The looks of a document; null gives the original's (<see cref="Original"/>), with the problem named.
    /// </summary>
    public static BuffLooks Parse(XDocument? doc) => Parse(doc, LookNames.Any);

    static BuffLooks Parse(XDocument? doc, LookNames names)
    {
        var l = new BuffLooks();
        var read = new LookReader(Path, l.Problems, names);
        if (doc?.Root is not { } root)
        {
            foreach (var (buff, look) in Original.byBuff) l.byBuff[buff] = look;
            l.Wake = Original.Wake;
            l.Problems.Add($"{Path}: missing: the original's buff effects, none for a mod's");
            return l;
        }
        foreach (var e in root.Elements("Look"))
        {
            if (LookReader.Text(e.Attribute("buff")) is not { } buff)
            {
                read.Report(e, "a <Look> without a buff: left out");
                continue;
            }
            l.byBuff[buff] = Read(read, e, buff, $"<Look buff=\"{buff}\">");
        }
        if (root.Elements("Default").LastOrDefault() is { } d) l.Default = Read(read, d, "", "<Default>");
        l.Wake = read.Effect(root.Elements("Wake").LastOrDefault()?.Attribute("effect"), "<Wake>") ?? "";
        return l;
    }

    static BuffLook Read(LookReader read, XElement e, string buff, string entry) => new(buff)
    {
        Effect = read.Effect(e.Attribute("effect"), entry) ?? "",
        Bone = LookReader.Text(e.Attribute("bone")),
        WhileMoving = read.Flag(e.Attribute("whileMoving"), entry),
    };

    /// <summary>
    /// The looks of a match's buffs by their places (the bits of <see cref="Sadk.Engine.Simulation.CarriedBuffs"/>), null where
    /// nothing shows; a buff without a look and without a default is reported.
    /// </summary>
    public BuffLook?[] For<TBuff>(BuffSet<TBuff> buffs, Action<string>? report = null) where TBuff : class, IBuffKind
    {
        ArgumentNullException.ThrowIfNull(buffs);
        var looks = new BuffLook?[buffs.Count];
        for (int i = 0; i < looks.Length; i++)
        {
            string name = buffs.NameAt(i);
            var look = byBuff.GetValueOrDefault(name) ?? Default;
            if (look is null) report?.Invoke($"buff {name}: no <Look> in {Path}: nothing shows");
            looks[i] = look is { Effect.Length: > 0 } ? look : null;
        }
        return looks;
    }
}
