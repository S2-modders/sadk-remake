using Godot;
using League.Client.Orders;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;

namespace League.Client.Panels;

/// <summary>
/// The hero's panel at the lower edge (<c>&lt;heroPanel&gt;</c>): the champ's name, its level and the way to the next, its life, or
/// the time until it is back, its stats, the ability's button with the cooldown running down, the coin, the bag's four places and
/// the four worn items. Above it stand the buttons of the recall and the shop, a recall under way and what the simulation refused.
/// </summary>
sealed class HeroPanel
{
    /// <summary>
    /// How long a refusal stands, in seconds.
    /// </summary>
    const double RefusalSeconds = 2.5;

    readonly LeagueScreen screen;
    readonly LeagueLayout layout;
    readonly Control panel;
    readonly Label name, level, life, coin, stats, cooldown, refusal, recallTime;
    readonly UiProgress lifeBar, levelBar, recallBar;
    readonly UiButton ability;
    readonly Control shade;
    readonly float shadeHeight;
    readonly UiGoodButton[] bag = new UiGoodButton[LeagueGoodDef.Bag], worn = new UiGoodButton[4];
    // what is written now: a label is set when its value changes
    (string Champ, int Life, int MaxLife, int Back) shownLife = ("?", -1, -1, -1);
    HeroStats? shownStats;
    string[]? shownBag, shownWorn;
    int shownCoin = -1, shownCooldown = -1, shownLevel = -1, shownExperience = -1, shownRecall = -1;
    ulong refusedAt;

    public HeroPanel(LeagueScreen screen, LeagueLayout layout)
    {
        this.screen = screen;
        this.layout = layout;
        panel = layout.Panel("heroPanel");
        name = Text("name");
        level = Text("level");
        life = Text("life");
        coin = Text("coin");
        stats = Text("stats");
        cooldown = Text("cooldown");
        refusal = Text("refusal");
        refusal.Text = "";
        recallTime = Text("recallTime");
        lifeBar = panel.GetNode<UiProgress>("lifeBar");
        levelBar = panel.GetNode<UiProgress>("levelBar");
        recallBar = panel.GetNode<UiProgress>("recallBar");
        var recall = panel.GetNode<UiButton>("recall");
        recall.Pressed += () => screen.Orders?.Do(HeroOrders.Recall);
        UiBuilder.SetKeyAction(recall, HeroOrders.Recall);
        ability = panel.GetNode<UiButton>("ability");
        shade = panel.GetNode<Control>("abilityShade");
        shadeHeight = shade.Size.Y;
        // the shade and the number stand on the button, not in the way of its click
        ability.Pressed += () => screen.Orders?.Do(HeroOrders.Ability);
        UiBuilder.SetKeyAction(ability, HeroOrders.Ability);
        panel.GetNode<UiButton>("shop").Pressed += screen.ToggleShop;
        for (int i = 0; i < bag.Length; i++) bag[i] = Slot("bag", i);
        for (int i = 0; i < worn.Length; i++)
        {
            worn[i] = Slot("worn", i);
            worn[i].TooltipText = SlotTip(i);
        }
        panel.Visible = false;
    }

    Label Text(string of) => panel.GetNode<Label>($"{of}/Text");

    UiGoodButton Slot(string row, int i)
    {
        var e = layout.Element("heroPanel").Child(row);
        var slot = (UiGoodButton)layout.Copy(e, panel, new Vector2(i * e.Float("step", 42f), 0), "goodbutton");
        slot.Name = $"{row}{i}";
        slot.ClickSound = false;
        return slot;
    }

    static string SlotTip(int slot) => LeagueLayout.Text($"!league.slot.{((ItemSlot)slot).ToString().ToLowerInvariant()}");

    /// <summary>
    /// The refusal of an order, by its code.
    /// </summary>
    public void Refuse(string code)
    {
        refusal.Text = LeagueLayout.Text($"!league.refused.{code}");
        refusedAt = Time.GetTicksMsec();
    }

    /// <summary>
    /// The frame's state; hidden before a champ is chosen.
    /// </summary>
    public void Show(HeroState? state, int tick)
    {
        panel.Visible = state is { Champ.Length: > 0 };
        if (refusal.Text.Length > 0 && Time.GetTicksMsec() - refusedAt > RefusalSeconds * 1000) refusal.Text = "";
        if (state is not { Champ.Length: > 0 } s) return;
        ShowLife(s, tick);
        ShowLevel(s);
        ShowRecall(s, tick);
        ShowAbility(s, tick);
        if (s.Coin != shownCoin) coin.Text = (shownCoin = s.Coin).ToString(System.Globalization.CultureInfo.CurrentCulture);
        if (s.Stats != shownStats)
        {
            shownStats = s.Stats;
            stats.Text = LeagueLayout.Text("!league.stats", s.Stats.Damage, s.Stats.Armour, s.Stats.Speed);
        }
        if (shownBag is null || !shownBag.AsSpan().SequenceEqual(s.Bag)) Fill(bag, shownBag = s.Bag, _ => "");
        if (shownWorn is null || !shownWorn.AsSpan().SequenceEqual(s.Worn)) Fill(worn, shownWorn = s.Worn, SlotTip);
    }

    void ShowLife(HeroState s, int tick)
    {
        int back = s.Hero.IsValid || s.ReturnsAtTick < 0 ? -1 : Seconds(s.ReturnsAtTick - tick);
        var now = (s.Champ, s.Life, s.MaxLife, back);
        if (now == shownLife) return;
        if (shownLife.Champ != s.Champ)
        {
            name.Text = LeagueLayout.Text($"!{s.Champ}");
            string key = layout.Definition<LeagueChampDef>(LeagueNames.ChampKind, s.Champ)?.Ability ?? "";
            ability.Icon?.SetDeferred("texture", layout.AbilityPicture(key)!);
            ability.TooltipText = $"{LeagueLayout.Text($"!{key}")}\n{LeagueLayout.Text($"!{key}.text")}";
        }
        shownLife = now;
        life.Text = back >= 0 ? LeagueLayout.Text("!league.returns", back) : $"{s.Life} / {s.MaxLife}";
        lifeBar.Value = s.MaxLife > 0 ? (float)s.Life / s.MaxLife : 0f;
    }

    void ShowLevel(HeroState s)
    {
        if (s.Level != shownLevel) level.Text = LeagueLayout.Text("!league.level", shownLevel = s.Level);
        if (s.Experience == shownExperience) return;
        shownExperience = s.Experience;
        // the last level's bar is full
        levelBar.Value = s.LevelTo > s.LevelFrom ? (float)(s.Experience - s.LevelFrom) / (s.LevelTo - s.LevelFrom) : 1f;
    }

    void ShowRecall(HeroState s, int tick)
    {
        int left = s.HomeAtTick > 0 ? Math.Max(0, s.HomeAtTick - tick) : -1;
        recallBar.Visible = left >= 0;
        if (left >= 0) recallBar.Value = 1f - (float)left / Math.Max(1, s.RecallTicks);
        int seconds = left < 0 ? -1 : Seconds(left);
        if (seconds == shownRecall) return;
        shownRecall = seconds;
        recallTime.Text = seconds < 0 ? "" : LeagueLayout.Text("!league.recall.time", seconds);
    }

    void ShowAbility(HeroState s, int tick)
    {
        int left = Math.Max(0, s.AbilityReadyAtTick - tick);
        bool usable = left == 0 && s.Hero.IsValid;
        shade.Visible = !usable;
        if (!usable)
        {
            float share = left == 0 || s.Cooldown <= 0 ? 1f : Math.Clamp((float)left / s.Cooldown, 0f, 1f);
            shade.Size = shade.Size with { Y = shadeHeight * share };
            shade.Position = shade.Position with { Y = ability.Position.Y + shadeHeight * (1f - share) };
        }
        int seconds = left == 0 ? 0 : Seconds(left);
        if (seconds == shownCooldown) return;
        shownCooldown = seconds;
        cooldown.Text = seconds == 0 ? "" : seconds.ToString(System.Globalization.CultureInfo.CurrentCulture);
    }

    // ticks as whole seconds of the game's time, rounded up
    int Seconds(int ticks) => Math.Max(0, (int)Math.Ceiling(ticks * screen.Match.Clock.TickInterval));

    void Fill(UiGoodButton[] slots, string[] keys, Func<int, string> empty)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            string key = i < keys.Length ? keys[i] : "";
            if (key.Length == 0)
            {
                slots[i].Clear();
                slots[i].TooltipText = empty(i);
                continue;
            }
            var ware = layout.Ware(key);
            if (slots[i].Icon is { } icon) icon.Texture = layout.PictureOf(ware);
            slots[i].TooltipText = ware is null ? key : string.Join('\n', layout.StatsOf(ware, shownLife.Champ).Prepend(LeagueLayout.Text($"!{key}")));
        }
    }
}
