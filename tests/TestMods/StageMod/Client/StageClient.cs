using Core.Game.Rendering;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Objects;
using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Settings;

namespace StageMod.Client;

/// <summary>
/// The client half of the stage: a match part that uses the screen, the pointer, the keys, the camera and the figures as a game of its own
/// on a map does (docs/remake/mod-surface.md §4.5), and in an unattended run checks what came of it (<see cref="StageCheck"/>).
/// </summary>
public sealed class Entry : IClientMod
{
    /// <summary>
    /// The mod's key, on the base game's info map key: in the match it is the mod's.
    /// </summary>
    public const string CentreKey = "stagemod.centre";

    public void OnLoad(ModContext ctx)
    {
        GD.Print("stagemod: client loaded");
        if (InputActions.Declare(CentreKey, [new InputEventKey { PhysicalKeycode = Key.Space }])) ctx.Own(new Undo(() => InputActions.Remove(CentreKey)));
        ctx.Register(MatchParts.Registry, "stagemod.stage", c =>
        {
            var stage = new StageNode(c);
            c.Renderer.AddChild(stage);
            GD.Print("stagemod: part installed");
            return stage.Installed;
        });
    }

    public void OnUnload(ModContext ctx) { }
}

/// <summary>
/// The stage's node: orders by the mouse, a ring under the followed actor, his name over his head.
/// </summary>
public sealed partial class StageNode : Node3D
{
    readonly MatchContext c = null!;
    readonly List<IDisposable> installed = new();
    readonly Dictionary<EntityId, string> actors = new();
    readonly IMatchHud? hud;
    readonly IWorldPointer? pointer;
    readonly IMatchCamera? camera;
    readonly GroundRing ring = null!;
    readonly Label name = null!;
    readonly MeshInstance3D? crown;
    readonly IDisposable? withoutBuilding;
    readonly StageCheck check = null!;

    public StageNode() { }

    public StageNode(MatchContext c)
    {
        this.c = c;
        Name = "Stage";
        ProcessMode = ProcessModeEnum.Always;
        // after the camera and the figures of the frame
        ProcessPriority = 1;
        (hud, pointer, camera) = (c.Services.Get<IMatchHud>(), c.Services.Get<IWorldPointer>(), c.Services.Get<IMatchCamera>());
        installed.Add(c.Events.On<EntityAdded>(e => { if (e.Kind == EntityKind.Settler && e.Type?.Key.StartsWith("stagemod.", StringComparison.Ordinal) == true && e.Owner == c.Local) actors[e.Id] = e.Type.Key; }));
        installed.Add(c.Events.On<EntityRemoved>(e => actors.Remove(e.Id)));
        installed.Add(c.Events.On<BuildingAdded>(e => { if (e.Owner == c.Local && !House.IsValid) House = e.Id; }));
        AddChild(ring = new GroundRing(c.Render, "Ring", gaps: 3, fill: 0.2f));
        if (ModelNodes.Make(c.Render, "lobby/avatars/Crown_Bavarian_Male.KEX", "lobby/avatars/Crown.KEX") is { } made) AddChild(crown = made);
        name = new Label { Text = c.Players.NameOf(c.Local), Modulate = c.Colours.Of(c.Local) };
        check = new StageCheck(this);
        if (c.Services.Get<IMatchControls>() is { } hands)
        {
            installed.Add(withoutBuilding = hands.WithoutBuilding());
            installed.Add(hands.OnMouse(Click));
            installed.Add(hands.OnKey(StageMod.Client.Entry.CentreKey, () =>
            {
                check.Keys++;
                if (Actor("miner") is { IsValid: true } miner) camera?.Follow(miner);
            }));
        }
        if (hud is null) return;
        installed.Add(hud.Hide("goodInfoPanel", "selectionPicBG"));
        if (hud.Layout("game/ui/layout/stagemod.xml") is { } layout) Board = hud.Add(layout.Child("board"));
        hud.AddOverWorld(name);
    }

    internal MatchContext Match => c;
    internal IMatchHud? Hud => hud;
    internal IWorldPointer? Pointer => pointer;
    internal IMatchCamera? Camera => camera;
    internal GroundRing Ring => ring;
    internal Control? Board { get; }
    internal MeshInstance3D? Crown => crown;

    /// <summary>
    /// The local player's first building.
    /// </summary>
    internal EntityId House { get; private set; } = EntityId.None;

    /// <summary>
    /// The building offered again, as when the match gives it back.
    /// </summary>
    internal void OfferBuilding() => withoutBuilding?.Dispose();

    /// <summary>
    /// The local player's actor of a kind, or none.
    /// </summary>
    internal EntityId Actor(string kind) => actors.FirstOrDefault(a => a.Value == "stagemod." + kind, new(EntityId.None, "")).Key;

    // a left click sends the miner there; the base game's selection and build menu never see it
    bool Click(InputEventMouseButton b)
    {
        if (b.ButtonIndex != MouseButton.Left) return false;
        check.Clicks++;
        if (b.Pressed && pointer?.CellAt(b.Position) is { } cell && Actor("miner") is { IsValid: true } miner) c.Submit(new SendActor(miner.Value, cell.X, cell.Y));
        return true;
    }

    /// <summary>
    /// What the match gives back when it closes.
    /// </summary>
    public IDisposable Installed => new Undo(() =>
    {
        foreach (var i in installed) i.Dispose();
        if (IsInstanceValid(name)) name.QueueFree();
        if (IsInstanceValid(this)) QueueFree();
    });

    public override void _Process(double delta)
    {
        if (c.Renderer.Services.Get<ICharacterPlaces>() is { } places && Actor("miner") is { IsValid: true } miner && places.TryHead(miner.Value, out var head)
            && places.Get(miner.Value) is { } figure)
        {
            float step = c.Geometry.StepX;
            ring.Draw(figure.Transform.Origin, 1.6f * step, 0.2f * step, c.Colours.Of(c.Local), (float)c.Renderer.Clock.Game * 0.1f);
            name.Position = c.Renderer.Camera.UnprojectPosition(head) - new Vector2(name.Size.X / 2, name.Size.Y);
            if (crown is not null && places.BoneIndex(miner.Value, "Bip01 Head") is >= 0 and var bone && places.TryAttachment(miner.Value, bone, out var at))
                crown.GlobalTransform = at.ScaledLocal(Vector3.One * places.ScaleOf(miner.Value));
        }
        check.Frame();
    }
}

/// <summary>
/// The stage's check of itself, one step after another once the actors are drawn: a line <c>stagemod: ok …</c> or <c>stagemod: FAILED …</c>
/// for each, the last of them <c>done</c>; with the environment variable <c>STAGEMOD_SHOTS</c> two pictures into the folder it names.
/// </summary>
sealed class StageCheck(StageNode stage)
{
    int frame, begun = -1;
    readonly List<Vector2> seen = new();
    float? level;
    Vector3? last;
    float walked;
    int waited;
    MapPos plot = MapPos.None;
    Vector3 stood;

    // the tick the flashes are over by
    int flashEnds = int.MaxValue;

    public int Keys, Clicks;

    static void Say(bool ok, string what) => GD.Print($"stagemod: {(ok ? "ok" : "FAILED")} {what}");

    public void Frame()
    {
        frame++;
        var c = stage.Match;
        if (frame == 1) GD.Print($"stagemod: on the stage: screen {stage.Hud is not null}, pointer {stage.Pointer is not null}, camera {stage.Camera is not null}, board {stage.Board is not null}");
        var miner = stage.Actor("miner");
        if (c.Renderer.Services.Get<ICharacterPlaces>() is not { } places || c.Renderer.Services.Get<ICharacterStage>() is not { } figures)
        {
            if (frame == 100) Say(false, "the map has no character layer");
            return;
        }
        if (begun < 0)
        {
            // never silent: what it waits for is said
            if (frame % 100 == 0) GD.Print($"stagemod: waiting in frame {frame}: tick {c.Clock.Tick}, miner {miner.Value}");
            if (c.Clock.Tick < 20 || !miner.IsValid) return;
            stage.Camera?.Follow(miner);
            begun = frame;
            GD.Print($"stagemod: begun in frame {frame}, tick {c.Clock.Tick}");
        }
        switch (frame - begun)
        {
            case 20:
                foreach (string kind in new[] { "miner", "queen", "deer", "guard" })
                    Say(places.Get(stage.Actor(kind).Value) is { Visual: not null, ClipIndex: >= 0 } r && places.TryHead(r.Id, out var head)
                        && head.Y - r.Transform.Origin.Y > 0.3f, $"{kind} is drawn, plays {places.Get(stage.Actor(kind).Value)?.Clip} and has a head");
                Say(places.ScaleOf(miner.Value) > places.ScaleOf(stage.Actor("guard").Value), "the miner is larger than a settler");
                break;
            case 24:
                var hud = stage.Hud;
                Say(hud?.Built<Control>("goodInfoPanel") is { Visible: false } bar && Shown(bar) is false, "the goods bar stays hidden when its own code shows it");
                Say(stage.Board is { Visible: true, Size.X: > 200 }, "the board stands in the screen");
                using (var more = hud?.Hide("miniMap")) Say(hud?.Built<Control>("miniMap") is { Visible: false }, "the minimap is hidden");
                Say(hud?.Built<Control>("miniMap") is { Visible: true }, "the minimap is back");
                break;
            case 28:
                // the pointer at the miner's middle: he is the one there
                if (places.Get(miner.Value) is { Drawn: true } m && places.TryHead(miner.Value, out var top))
                {
                    var at = c.Renderer.Camera.UnprojectPosition((m.Transform.Origin + top) / 2);
                    var hit = stage.Pointer!.HitAt(at);
                    Say(hit is { Cell: not null, Ground: not null } && hit.Settler.IsValid, $"the pointer finds a settler ({hit.Settler.Value}, the miner is {miner.Value})");
                    Say(stage.Pointer.SettlerNear(at, 30, id => id == miner) == miner && !stage.Pointer.SettlerNear(at, 30, _ => false).IsValid, "the miner is the settler nearest there");
                    if (c.Renderer.Services.Get<Core.Game.Rendering.Buildings.IBuildingPlaces>()?.WorldBounds(stage.House.Value) is { } walls)
                    {
                        var house = stage.Pointer.HitAt(c.Renderer.Camera.UnprojectPosition(walls.GetCenter()));
                        Say(house.Building == stage.House, $"the pointer finds the house ({house.Building.Value}, it is {stage.House.Value})");
                    }
                    else Say(false, "the house is not drawn");
                    Press(at + new Vector2(200, 60));
                }
                else Say(false, "the miner is not drawn");
                break;
            case 32:
                Say(Clicks == 2, $"the click on the world was the mod's ({Clicks} events)");
                Say(stage.Hud?.Shown == true && c.Services.Get<BuildController>() is { Mode: not 2 }, "no build menu opened");
                Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Space, Keycode = Key.Space, Pressed = true });
                Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Space, Keycode = Key.Space });
                break;
            case 36:
                Say(Keys == 1 && c.Services.Get<BuildController>() is { InfoMap: false }, $"the key was the mod's ({Keys})");
                break;
            case 100:
                // measured until he has walked a way, however many frames that takes
                if (places.Get(miner.Value) is { Drawn: true } walking)
                {
                    var at = walking.Transform.Origin;
                    // at one height: the ground he climbs moves him up in the picture, the camera follows his way over the map
                    level ??= at.Y;
                    walked += (last ?? at).DistanceTo(at);
                    last = at;
                    seen.Add(c.Renderer.Camera.UnprojectPosition(at with { Y = level.Value }));
                }
                if (walked < 8f && ++waited < 900)
                {
                    begun++;
                    break;
                }
                float wide = seen.Count == 0 ? float.MaxValue : seen.Max(p => p.X) - seen.Min(p => p.X), high = seen.Count == 0 ? float.MaxValue : seen.Max(p => p.Y) - seen.Min(p => p.Y);
                Say(stage.Camera?.Following == miner && walked >= 8f && wide < 1f && high < 1f,
                    $"the camera keeps the miner in his place ({wide:0.00} x {high:0.00} pixels over {seen.Count} frames, {walked:0.0} units walked)");
                break;
            case 134:
                foreach (string kind in new[] { "miner", "guard" }) Say(figures.Flash(stage.Actor(kind).Value, Colors.White, 1f) && places.Get(stage.Actor(kind).Value)!.InstanceValue > 0, $"the {kind} lights up");
                flashEnds = c.Clock.Tick + 15;
                Say(!figures.Flash(stage.Actor("deer").Value, Colors.White, 3f), "the deer does not");
                Say(places.Get(stage.Actor("queen").Value) is { Clip: { Length: > 0 } clip } queen && figures.PlayClip(queen.Id, clip, c.Clock.Tick, true, 2f)
                    && queen is { Once: true, Speed: 2f } && queen.ClipStartTick == c.Clock.Tick, "a clip played again, once and twice as fast");
                Say(stage.Ring is { Visible: true, MaterialOverride: not null }, "the ring lies on the ground");
                break;
            case 40:
                Shot("stage");
                break;
            case 60:
                // on his way again while the camera is looked at
                c.Submit(new SendActor(miner.Value, -1, -1));
                break;
            case 137:
                Shot("flash");
                break;
            case 140:
                Say(stage.Crown is { Visible: true } crown && places.TryHead(miner.Value, out var over) && crown.GlobalPosition.DistanceTo(over) < 1.5f, "the crown is on the miner's head");
                Say(c.Registry!.Entries(BaseKinds.Good).Select(e => (GoodDef)e.Definition).Any(g => stage.Hud!.PictureOf(g) is not null), "a good has its picture");
                Say(stage.Crown is not null && c.Services.Get<IWorldPointer>()!.Hovered is var h && (h.IsNone || c.Grids!.InMap(h)), "the pointer has a cell of the map or none");
                // the nearest plot, clicked as the base game's own click: with nothing offered it opens nothing
                plot = c.Grids is { } map && places.Get(miner.Value) is { Cell: { } cell }
                    ? HexGrid.Spiral(cell, 20).FirstOrDefault(p => map.InMap(p) && (map.ConstructionFlagsAt(p, c.Local) & 0x1f) != 0, MapPos.None) : MapPos.None;
                Say(!plot.IsNone, $"a building place near by: ({plot.X}, {plot.Y})");
                c.Services.Get<BuildController>()!.Click(plot);
                break;
            case 155:
                Say(c.Services.Get<BuildController>() is { Mode: not 2 }, "a click there opens no build menu while nobody builds");
                stage.OfferBuilding();
                c.Services.Get<BuildController>()!.Click(plot);
                break;
            case 170:
                Say(c.Services.Get<BuildController>() is { Mode: 2 }, "given back, the same click opens it");
                c.Services.Get<BuildController>()!.Placement.Reset();
                stage.Camera?.StopFollowing();
                Say(stage.Camera?.Following.IsValid == false, "the camera lets go");
                stood = c.Renderer.Camera.GlobalPosition;
                break;
            case 180:
                Say(c.Renderer.Camera.GlobalPosition.DistanceTo(stood) < 0.01f, "and stays where it is");
                stage.Camera?.FocusOn(new MapPos(plot.X + 25, plot.Y));
                break;
            case 184:
                Say(c.Renderer.Camera.GlobalPosition.DistanceTo(stood) > 20f, "it goes to a cell");
                break;
            case > 184 when c.Clock.Tick >= flashEnds:
                foreach (string kind in new[] { "miner", "guard" }) Say(places.Get(stage.Actor(kind).Value) is { InstanceValue: 0 } or { Drawn: false }, $"the {kind}'s light is out");
                begun = int.MaxValue / 2;
                Say(true, "done");
                break;
        }
    }

    // a picture of the window into the folder STAGEMOD_SHOTS names
    void Shot(string name)
    {
        if (OS.GetEnvironment("STAGEMOD_SHOTS") is { Length: > 0 } folder) stage.GetViewport().GetTexture().GetImage().SavePng($"{folder}/{name}.png");
    }

    static bool Shown(Control widget)
    {
        widget.Visible = true;
        return widget.Visible;
    }

    static void Press(Vector2 at)
    {
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at });
        Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = at, GlobalPosition = at });
    }
}
