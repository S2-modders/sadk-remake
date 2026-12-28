using Core.Game.Rendering.Avatars;
using Godot;
using League.Client.Figures;
using Sadk.Presentation.Ui;

namespace League.Client.Panels;

/// <summary>
/// The choice of a champ at the match's start (<c>&lt;pickPanel&gt;</c>): a card for each champ of the registry with its figure, its
/// name, its role and its ability, in rows of the layout's <c>columns</c>; a click chooses it. It goes with the choice, or when the
/// time for it is over.
/// </summary>
sealed class PickPanel
{
    readonly LeagueScreen screen;
    readonly Control panel;
    readonly Label time;
    readonly int until;
    int shown = -1;
    // the figures' pictures, not to be seen before each has been drawn: until then they hold whatever was in the memory
    readonly List<AvatarView> figures = new();
    int frames;

    // the frames a picture needs to be drawn in
    const int FramesToDraw = 4;

    public PickPanel(LeagueScreen screen, LeagueLayout layout)
    {
        this.screen = screen;
        var c = screen.Match;
        panel = layout.Panel("pickPanel");
        time = panel.GetNode<Label>("time/Text");
        until = layout.Definition<LeagueHeroRulesDef>(HeroNames.RulesKind, HeroNames.Rules)?.PickTicks ?? 0;
        var card = layout.Element("pickPanel").Child("card");
        var champs = c.Registry?.Entries(LeagueNames.ChampKind) ?? [];
        int columns = Math.Max(1, card.Int("columns", 6));
        var step = card.Pair("step") ?? new Vector2(200f, 300f);
        for (int i = 0; i < champs.Count; i++)
        {
            string key = champs[i].Key;
            var champ = (LeagueChampDef)champs[i].Definition;
            int row = i / columns, inRow = Math.Min(columns, champs.Count - row * columns);
            var place = new Vector2((panel.Size.X - step.X * inRow) / 2f + i % columns * step.X, row * step.Y);
            var made = (UiButton)layout.Copy(card, panel, place, "button");
            made.Name = key.Replace('.', '_');
            made.GetNode<Label>("name/Text").Text = LeagueLayout.Text($"!{key}");
            made.GetNode<Label>("role/Text").Text = LeagueLayout.Text($"!{key}.role");
            made.GetNode<Label>("ability/Text").Text = LeagueLayout.Text($"!{champ.Ability}");
            made.GetNode<Label>("abilityText/Text").Text = LeagueLayout.Text($"!{champ.Ability}.text");
            if (made.GetNodeOrNull<TextureRect>("picture/Shape") is { } picture) picture.Texture = layout.AbilityPicture(champ.Ability);
            if (made.GetNodeOrNull<AvatarView>("figure") is { } figure)
            {
                figure.AvatarName = champ.Figure;
                figure.Modulate = Colors.Transparent;
                figures.Add(figure);
            }
            made.Pressed += () => screen.Pick(key);
        }
        panel.Visible = false;
    }

    /// <summary>
    /// Shown while the local player has a side and no champ. Orders before the first tick are dropped, so it waits for that.
    /// </summary>
    public void Show(HeroState? state, int tick)
    {
        panel.Visible = state is { Champ.Length: 0 } && tick > 0;
        if (!panel.Visible) return;
        if (++frames == FramesToDraw)
            foreach (var figure in figures) figure.Modulate = Colors.White;
        int left = Math.Max(0, (int)Math.Ceiling((until - tick) * screen.Match.Clock.TickInterval));
        if (left == shown) return;
        shown = left;
        time.Text = LeagueLayout.Text("!league.pick.time", left);
    }
}
