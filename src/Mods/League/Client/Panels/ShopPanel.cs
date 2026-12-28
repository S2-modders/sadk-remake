using Core.Game.Rendering;
using Godot;
using League.Client.Orders;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Presentation.Ui;

namespace League.Client.Panels;

/// <summary>
/// The shop (<c>&lt;shopPanel&gt;</c>): the goods and the consumables of the registry with their prices, and the items in a group for
/// each body slot, each with the two goods it is built from: those in the bag are lit. The tip says what a ware gives, an item with
/// its goods. A click buys. The names of the worn items are gold. What cannot be bought now is grey, and its tip says why: the
/// heroes' own rule answers that (<see cref="WaresQuery"/>), asked while the shop is open.
/// </summary>
sealed class ShopPanel
{
    static readonly Color Grey = new(0.42f, 0.42f, 0.42f, 0.9f), Dim = new(0.72f, 0.72f, 0.72f), Gold = new(1f, 0.8f, 0.35f), Missing = new(0.5f, 0.5f, 0.5f);

    sealed record Ware(string Key, StatDef Definition, UiButton Button)
    {
        /// <summary>What it is and gives the local player's champ.</summary>
        public string Tip { get; set; } = "";
    }

    readonly LeagueScreen screen;
    readonly LeagueLayout layout;
    readonly Control panel;
    readonly Label coin;
    readonly List<Ware> wares = new();
    readonly WaresQuery question;
    StandingQuery<string?[]>? asked;
    IDisposable? cancel;
    string?[]? shown;
    string[]? shownBag, shownWorn;
    int shownCoin = -1;
    // the champ the tips are written for
    string? champ;

    public ShopPanel(LeagueScreen screen, LeagueLayout layout)
    {
        this.screen = screen;
        this.layout = layout;
        var c = screen.Match;
        panel = layout.Panel("shopPanel");
        coin = panel.GetNode<Label>("coin/Text");
        panel.GetNode<UiButton>("close").Pressed += Toggle;
        UiBuilder.SetKeyAction(panel.GetNode<UiButton>("close"), HeroOrders.Shop);
        var goods = c.Registry?.Entries(LeagueNames.GoodKind).ToList() ?? [];
        // the components first, the consumables on rows of their own
        Grid("good", goods.Where(e => !((LeagueGoodDef)e.Definition).Consumable).Select(e => (e.Key, (StatDef)e.Definition)));
        Grid("consumable", goods.Where(e => ((LeagueGoodDef)e.Definition).Consumable).Select(e => (e.Key, (StatDef)e.Definition)));
        var items = (c.Registry?.Entries(LeagueNames.ItemKind) ?? []).Select(e => (e.Key, Definition: (LeagueItemDef)e.Definition)).ToList();
        var groups = layout.Element("shopPanel").Child("groups");
        foreach (var slot in Enum.GetValues<ItemSlot>())
            Grid("item", items.Where(i => i.Definition.Slot == slot).Select(i => (i.Key, (StatDef)i.Definition)), groups.Child(slot.ToString()).Pair("pos"));
        question = WaresQuery.For(c.Local, wares.Select(w => w.Key));
        panel.Visible = false;

        // the wares as buttons in the element's columns, from its own place or a group's on
        void Grid(string element, IEnumerable<(string Key, StatDef Definition)> all, Vector2? from = null)
        {
            var e = layout.Element("shopPanel").Child(element);
            int columns = Math.Max(1, e.Int("columns", 4)), i = 0;
            var step = e.Pair("step") ?? new Vector2(64, 64);
            foreach (var (key, definition) in all)
            {
                var button = (UiButton)layout.Copy(e, panel, (from ?? Vector2.Zero) + new Vector2(i % columns, i / columns) * step, "button");
                button.Name = key.Replace('.', '_');
                Fill(button, key, definition);
                i++;
            }
        }

        void Fill(UiButton button, string key, StatDef definition)
        {
            int price = definition is LeagueItemDef item ? item.Price : ((LeagueGoodDef)definition).Price;
            Picture(button, "picture", layout.PictureOf(definition));
            button.GetNode<Label>("price/Text").Text = price.ToString(System.Globalization.CultureInfo.CurrentCulture);
            if (button.GetNodeOrNull<Label>("name/Text") is { } label) label.Text = LeagueLayout.Text($"!{key}");
            if (definition is LeagueItemDef built)
            {
                Picture(button, "first", layout.PictureOf(layout.Ware(built.First)));
                Picture(button, "second", layout.PictureOf(layout.Ware(built.Second)));
            }
            button.Pressed += () => screen.Buy(key);
            wares.Add(new Ware(key, definition, button));
        }

        static void Picture(Control button, string element, Texture2D? texture)
        {
            if (button.GetNodeOrNull<TextureRect>($"{element}/Shape") is { } shape) shape.Texture = texture;
        }
    }

    // the name of a ware, what it gives the champ and, for an item, its goods and slot
    string TipOf(Ware ware)
    {
        var lines = new List<string> { LeagueLayout.Text($"!{ware.Key}") };
        lines.AddRange(layout.StatsOf(ware.Definition, champ!));
        if (ware.Definition is LeagueItemDef built)
        {
            lines.Add(LeagueLayout.Text("!league.built", LeagueLayout.Text($"!{built.First}"), LeagueLayout.Text($"!{built.Second}")));
            lines.Add(LeagueLayout.Text($"!league.slot.{built.Slot.ToString().ToLowerInvariant()}"));
        }
        return string.Join('\n', lines);
    }

    // the goods of the bag lit in every item's recipe, the names of the worn items gold
    void Mark(HeroState state)
    {
        shownBag = state.Bag;
        shownWorn = state.Worn;
        foreach (var ware in wares)
        {
            if (ware.Definition is not LeagueItemDef item) continue;
            var bag = state.Bag.ToList();
            Light("first", bag.Remove(item.First));
            Light("second", bag.Remove(item.Second));
            if (ware.Button.GetNodeOrNull<Label>("name/Text") is { } name) name.SelfModulate = state.Worn.Contains(ware.Key) ? Gold : Colors.White;

            void Light(string element, bool held)
            {
                if (ware.Button.GetNodeOrNull<TextureRect>($"{element}/Shape") is { } shape) shape.SelfModulate = held ? Colors.White : Missing;
            }
        }
    }

    public bool Open => panel.Visible;

    /// <summary>
    /// Opens the shop, or closes it. It opens anywhere, so a player can read it on the way; buying needs the hero at the shop.
    /// </summary>
    public void Toggle()
    {
        panel.Visible = !panel.Visible && screen.Own is { Champ.Length: > 0 };
        cancel?.Dispose();
        cancel = null;
        if (panel.Visible)
        {
            asked = screen.Match.Watch(question);
            // while it is open the key that closes the game's boxes closes it
            cancel = screen.Match.Services.Get<IMatchControls>()?.OnKey("ui_cancel", Toggle);
        }
        else
        {
            asked?.Dispose();
            asked = null;
            shown = null;
        }
    }

    /// <summary>
    /// The frame's state while it is open.
    /// </summary>
    public void Show(HeroState? state)
    {
        if (!panel.Visible || asked is null || state is null) return;
        if (champ != state.Champ)
        {
            champ = state.Champ;
            foreach (var ware in wares) ware.Tip = TipOf(ware);
            // written with the next answer
            shown = null;
        }
        if (state.Coin != shownCoin) coin.Text = (shownCoin = state.Coin).ToString(System.Globalization.CultureInfo.CurrentCulture);
        if (shownBag is null || shownWorn is null || !shownBag.AsSpan().SequenceEqual(state.Bag) || !shownWorn.AsSpan().SequenceEqual(state.Worn)) Mark(state);
        if (!screen.Match.Host.TryAnswer(asked, out var refusals) || shown is not null && shown.AsSpan().SequenceEqual(refusals)) return;
        shown = refusals;
        for (int i = 0; i < wares.Count && i < refusals.Length; i++)
        {
            var ware = wares[i];
            ware.Button.Disabled = refusals[i] is not null;
            // most items lack their goods most of the time: they stay readable
            ware.Button.Modulate = refusals[i] is null ? Colors.White : ware.Definition is LeagueItemDef ? Dim : Grey;
            ware.Button.TooltipText = refusals[i] is { } why ? $"{ware.Tip}\n{LeagueLayout.Text($"!league.refused.{why}")}" : ware.Tip;
        }
    }
}
