using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.InfoMaps;

/// <summary>
/// The info maps 2 and 3: the original's overlay panel (<c>nMenu::OverlayPanel</c>, <c>menuingame.xml &lt;overlayPanel&gt;</c>;
/// ingame-ui.md §3.8.6, hud-panels.md §3.6.1) with its building, soldier and fight overlays (<see cref="BuildingOverlayView"/>,
/// <see cref="SoldierOverlayView"/>, <see cref="FightOverlayView"/>).
/// <para>
/// Layers (<c>OverlayPanel::SetLayerEnabled</c> S 0061fa40): five switches; 2, 3 and 4 are on from the start
/// (<c>LoadFromXml</c> S 0061fc60), 0 and 1 are toggled by <c>btInfoMap2</c> (hotkey <c>e</c>) and <c>btInfoMap3</c>
/// (<c>m</c>) (<c>nMenu::Game::OnButtonClick</c> S 005eb850, <c>ToggleLayer</c> S 0061faf0). An overlay shows while its anchor
/// projects onto the screen, its own test passes and its category's layer is on, fading in or out over 0.2 s
/// (<c>Overlay::SetWorldPosition</c> S 0063d870); it is placed with its centre on the anchor, lifted by a fraction of the
/// screen height, and never scaled. Overlays are drawn in the order they were made. The panel's <c>alphaPlane</c> has no shape
/// in the layout and draws nothing; it is not built.
/// </para>
/// <para>
/// What has an overlay, where it stands and what it shows is its kind's (<see cref="InfoOverlayKinds.Registry"/>): the original's
/// building, soldier and fight overlays are core.game's entries, a mod's stand beside them on the same layers and fades.
/// </para>
/// </summary>
public sealed partial class InfoOverlayPanel : Control
{
    /// <summary>
    /// The icon set of the missing goods (<c>iconconfig.xml &lt;SmallRedGoods&gt;</c>, IconConfig <c>smallRedGoodIcons</c>).
    /// </summary>
    public const string SmallRedGoods = "SmallRedGoods";

    /// <summary>
    /// The player colours of <c>iconconfig.xml</c> (<see cref="InfoMapRules.PlayerColours"/>).
    /// </summary>
    public const string PlayerColors = "PlayerColors";

    /// <summary>
    /// The templates of the soldier and fight overlays in <c>templates.xml</c> (<c>OverlaySoldier::InitAndAttachToParent</c>
    /// S 0063e030, <c>OverlayFight::InitAndAttachToParent</c> S 0063e3b0).
    /// </summary>
    public const string SoldierTemplate = "overlaySoldier", FightTemplate = "overlayFight";

    readonly Func<IWorldView> world = null!;
    readonly Func<IMatchHost?> host = static () => null;
    // the kinds with an object of each for this match, and where each makes and removes its overlays
    readonly (string Name, InfoOverlayKind Kind)[] kinds = [];
    readonly Overlays[] editors = [];
    // the overlays' question of the world, one for the whole match, and by kind the overlays it names now and those it names next
    readonly OverlayQuestion question = new(-1, []);
    readonly WatchedAnswer<OverlayQuestion, OverlayContent> watched = new();
    readonly EntityId[][] asked = [];
    readonly List<EntityId>[] want = [];
    // the question a Sync asks (answered at once while the match is set up)
    readonly Questions questions = null!;
    readonly OverlayScene scene = null!;
    readonly int local;
    // in the order they were made
    readonly Dictionary<(int Kind, EntityId Id), InfoOverlay> overlays = new();
    readonly bool[] layers = InfoMapRules.StartLayers();

    public InfoOverlayPanel() { }

    /// <param name="ui">builds the overlays from <c>templates.xml</c></param>
    /// <param name="templates">the document <c>templates.xml</c></param>
    /// <param name="icons">the match's <c>iconconfig.xml</c> (the missing goods' icons, the empty good, the player colours)</param>
    /// <param name="world">the world whose views are read</param>
    /// <param name="geometry">the shown map's geometry</param>
    /// <param name="local">the local player</param>
    /// <param name="characterTop">the top of an entity's character this frame, null when it is not drawn
    /// (<see cref="Characters.CharacterLayer.TryTop"/>); without it soldier overlays never show</param>
    /// <param name="palette">the players' colours, whose interface colours tint the soldiers' overlays (null: the original's eight of
    /// <c>iconconfig.xml</c>)</param>
    /// <param name="host">the host the overlays' question is asked of (<see cref="OverlayQuestion"/>); null or a null host
    /// answers it at once from <paramref name="world"/></param>
    public InfoOverlayPanel(UiBuilder ui, XDocument? templates, Panels.IconConfig icons, Func<IWorldView> world, MapGeometry geometry, int local,
                            Func<EntityId, Vector3?>? characterTop = null, PlayerPalette? palette = null, Func<IMatchHost?>? host = null)
    {
        this.world = world;
        if (host is not null) this.host = host;
        questions = new Questions(this.host, world);
        this.local = local;
        scene = new OverlayScene
        {
            Ui = ui, Templates = templates, Local = local, Geometry = geometry, CharacterTop = characterTop, Icons = icons,
            PlayerColours = palette?.Interface ?? InfoMapRules.PlayerColours(icons.Document?.Root?.Element(PlayerColors)),
            Looks = () => PlotLooks.OfHost(this.host()),
        };
        kinds = InfoOverlayKinds.Make();
        question = new OverlayQuestion(local, kinds);
        editors = new Overlays[kinds.Length];
        asked = new EntityId[kinds.Length][];
        want = new List<EntityId>[kinds.Length];
        for (int i = 0; i < kinds.Length; i++) (editors[i], asked[i], want[i]) = (new Overlays(this, i), [], new());
        foreach (var (_, kind) in kinds) kind.Open(scene);
        Name = "OverlayPanel";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    /// <summary>
    /// A layer is on.
    /// </summary>
    public bool Layer(int index) => index >= 0 && index < layers.Length && layers[index];

    /// <summary>
    /// <c>ToggleLayer</c> S 0061faf0: <c>btInfoMap2</c> toggles layer 0 (productivity), <c>btInfoMap3</c> layer 1 (military).
    /// </summary>
    public void ToggleLayer(int index)
    {
        if (index < 0 || index >= layers.Length) return;
        layers[index] = !layers[index];
    }

    /// <summary>
    /// The overlays of a kind, by its name in <see cref="InfoOverlayKinds.Registry"/>.
    /// </summary>
    public int CountOf(string kind) => overlays.Keys.Count(k => kinds[k.Kind].Name == kind);

    /// <summary>
    /// The building overlays.
    /// </summary>
    public int Count => CountOf(InfoOverlayKinds.Building);

    /// <summary>
    /// The overlays shown now (fully or fading): the entity each belongs to, its kind's name and its view.
    /// </summary>
    public IEnumerable<(EntityId Entity, string Kind, Control View)> Shown =>
        overlays.Where(o => o.Value.View.Visible).Select(o => (o.Key.Id, kinds[o.Key.Kind].Name, o.Value.View));

    /// <summary>
    /// The world's events, told to every kind (<see cref="InfoOverlayKind.Apply"/>). An entity that is removed loses its overlays:
    /// a building's (S 005eadb0), a fight's (slot 14), and a settler's as well [the remake's own guard: the original's soldier
    /// leaves its fight before it is deleted].
    /// </summary>
    public void Apply(SimEvent e)
    {
        for (int i = 0; i < kinds.Length; i++) kinds[i].Kind.Apply(e, editors[i]);
        if (e is EntityRemoved r)
            for (int i = 0; i < kinds.Length; i++) Remove(i, r.Id);
    }

    /// <summary>
    /// Takes what the world holds now (the match's start, a loaded game), the kinds in their order: the local player's buildings,
    /// the fights and the soldiers in a fight, then the mods'.
    /// </summary>
    public void Sync() => questions.Ask(new OverlayStartsQuery(kinds, local), starts =>
    {
        foreach (var (kind, start) in starts) Add(kind, start);
    });

    sealed class Overlays(InfoOverlayPanel panel, int kind) : IInfoOverlays
    {
        public void Add(in OverlayStart start) => panel.Add(kind, start);

        public void Remove(EntityId id) => panel.Remove(kind, id);
    }

    void Add(int kind, in OverlayStart start)
    {
        if (overlays.ContainsKey((kind, start.Id))) return;
        var overlay = new InfoOverlay(start.Id);
        if (!start.Cell.IsNone) (overlay.Anchor, overlay.Placed) = (scene.PointOf(start.Cell), true);
        if (kinds[kind].Kind.Make(overlay, start) is not { } view) return;
        view.Visible = false;
        overlay.View = view;
        AddChild(view);
        overlays[(kind, start.Id)] = overlay;
    }

    void Remove(int kind, EntityId id)
    {
        if (overlays.Remove((kind, id), out var o)) o.View.QueueFree();
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        questions.Take();
        if (overlays.Count == 0 || GetViewport().GetCamera3D() is not { } camera) return;
        var viewport = GetViewportRect().Size;
        var eye = camera.GlobalTransform;
        // the overlays' content as their question answers it for this frame (null until the first answer)
        var content = watched.TryAnswer(host(), world(), question, out var answered) ? answered : null;
        foreach (var w in want) w.Clear();
        foreach (var ((k, id), e) in overlays)
        {
            var kind = kinds[k].Kind;
            bool always = kind.AsksHidden;
            if (always) want[k].Add(id);
            if (!kind.Place(e, content))
            {
                Hide(e);
                Advance(e, delta);
                continue;
            }
            // hidden on a layer that is off, with no fade running: nothing of it changes, wherever the camera goes
            bool on = e.Category < 0 || e.Category >= layers.Length || layers[e.Category];
            if (!on && e.Fade is null && !e.View.Visible) continue;
            // an anchor in the camera's own plane (a first-person camera standing in the building it belongs to) has no
            // point on the screen: Godot's projection divides by its depth and reports an error for 0. It counts as behind
            bool ahead = (e.Anchor - eye.Origin).Dot(-eye.Basis.Z) > 1e-4f && !camera.IsPositionBehind(e.Anchor);
            var p = ahead ? camera.UnprojectPosition(e.Anchor) : default;
            bool show = on && InfoMapRules.OnScreen(p, viewport, ahead);
            // [known] Overlay::SetWorldPosition S 0063d870 (disassembly 0063d9b2..0063da40): placed every frame, centred on its anchor; a
            // hidden overlay with no fade running ([+0x13c] == 0) and an enabled layer (OverlayPanel::IsLayerEnabled S 0061fae0)
            // fades in from 0
            // (FadeIn → nUi_FadeInObject S 004c3d50), a shown one with no fade running fades out, 0.2 s, linear; a running fade
            // finishes first. The fade advances after the placement (nUi::Object::Update)
            if (e.Fade is null)
            {
                if (show && !e.View.Visible)
                {
                    e.Alpha = 0;
                    e.Fade = 1;
                    e.View.Visible = true;
                }
                else if (!show && e.View.Visible) e.Fade = 0;
            }
            // the original places a hidden overlay too; here only one that shows is placed: a move is told to every control below
            // the view, and each of its pictures fits itself to its owner again (UiPixelSnap), so with a hidden overlay over each
            // of the player's buildings a moving camera laid thousands of controls out in every frame
            if (e.View.Visible) e.View.Position = InfoMapRules.Corner(p, e.View.Size, e.Lift, viewport.Y);
            Advance(e, delta);
            // the content is refreshed in every frame while the overlay shows (S 00641030, S 0063de50, S 0063e2d0), from the
            // answer of the overlays' question; the views apply only what changed. An overlay that shows is asked for, so its
            // content comes with the next answer
            if (!e.View.Visible) continue;
            if (!always) want[k].Add(id);
            if (content is not null) kind.Fill(e, content);
        }
        Want();
    }

    public override void _ExitTree() => watched.Dispose();

    // the overlays asked for from now on: a new object only when they are not the ones asked for already
    void Want()
    {
        bool same = true;
        for (int i = 0; i < want.Length; i++)
        {
            if (Same(asked[i], want[i])) continue;
            asked[i] = want[i].ToArray();
            same = false;
        }
        if (same) return;
        EntityId[] Of(string name) => Array.FindIndex(kinds, k => k.Name == name) is >= 0 and var i ? asked[i] : [];
        var others = new Dictionary<string, EntityId[]>(StringComparer.Ordinal);
        for (int i = 0; i < kinds.Length; i++)
            if (kinds[i].Name is not (InfoOverlayKinds.Building or InfoOverlayKinds.Soldier or InfoOverlayKinds.Fight)) others[kinds[i].Name] = asked[i];
        question.Wanted = new OverlayWanted(Of(InfoOverlayKinds.Building), Of(InfoOverlayKinds.Soldier), Of(InfoOverlayKinds.Fight)) { Others = others };
    }

    static bool Same(EntityId[] asked, List<EntityId> wanted)
    {
        if (asked.Length != wanted.Count) return false;
        for (int i = 0; i < asked.Length; i++)
            if (asked[i] != wanted[i]) return false;
        return true;
    }

    // the overlay's Hide [known] (vtbl +0x28 of the overlay vtables 007f68bc, 007f6a1c, 007f6b44, 007f6cc4 =
    // nUi::Object::Hide S 004a1130, which never touches the owned animations +0x134/+0x13c): hidden at once; a running fade
    // goes on (on the hidden overlay) and keeps a new one from starting until it ends (SetWorldPosition S 0063d870 tests the
    // owned animations' count)
    static void Hide(InfoOverlay e) => e.View.Visible = false;

    // the running fade's step (AnimationAlphaFade::Update S 004d2220, linear: the overlays fade without easing)
    static void Advance(InfoOverlay e, double delta)
    {
        if (e.Fade is { } to)
        {
            e.Alpha = Mathf.MoveToward(e.Alpha, to, (float)delta / InfoMapRules.FadeSeconds);
            if (e.Alpha == to)
            {
                e.Fade = null;
                // [known] the fade-out (nUi_FadeOutObject S 004c3c30: from 1 to 0) ends with the overlay hidden: AnimationAlphaFade::Stop
                // S 004d22c0 calls the target's Hide when the fade's target alpha is 0 (and sets the opacity back to 1, which
                // the next fade-in, starting from 0 with no fade running, replaces)
                if (to == 0) e.View.Visible = false;
            }
        }
        e.View.Modulate = new Color(1, 1, 1, e.Alpha);
    }
}
