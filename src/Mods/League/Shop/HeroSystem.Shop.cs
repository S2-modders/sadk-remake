using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace League;

/// <summary>
/// A hero's stats: what its champ has at its level and what its goods and items add. <see cref="Dodge"/> is the chance in percent
/// that a tower's shot misses it.
/// </summary>
public readonly record struct HeroStats(int Life, int Armour, int Damage, int Range, int Speed, int Haste, int Power, int Bounty, int Dodge)
{
    /// <summary>
    /// The life it regains again and again (<see cref="LeagueHeroRulesDef.HealTicks"/>).
    /// </summary>
    public int Regeneration { get; init; }

    /// <summary>
    /// The cells it sees farther than every hero does.
    /// </summary>
    public int Sight { get; init; }

    /// <summary>
    /// The cells its ability reaches farther around.
    /// </summary>
    public int Width { get; init; }

    /// <summary>
    /// These and a champ's, good's or item's own.
    /// </summary>
    public HeroStats With(StatDef d) => this with
    {
        Life = Life + d.Life, Armour = Armour + d.Armour, Damage = Damage + d.Damage, Range = Range + d.Range, Speed = Speed + d.Speed,
        Haste = Haste + d.Haste, Power = Power + d.Power, Bounty = Bounty + d.Bounty,
    };

    /// <summary>
    /// A champ's own at a level (null: the first).
    /// </summary>
    public HeroStats At(LeagueLevelDef? level) => level is null ? this : this with
    {
        Life = Life * (100 + level.Life) / 100, Damage = Damage * (100 + level.Damage) / 100, Armour = Armour + level.Armour, Power = Power + level.Power,
    };
}

/// <summary>
/// Coin, the shop, and what the hero's goods and items make of it.
/// </summary>
public sealed partial class HeroSystem
{
    // ── coin ───────────────────────────────────────────────────────────────────────────────────────────────────────

    void Trickle(HeroPlayer p)
    {
        if (Numbers.TrickleTicks > 0 && World.Tick % Numbers.TrickleTicks == 0) AddCoin(p, Numbers.TrickleCoin);
    }

    // a kill's coin: whole for the hero's own, a share for his wave's or tower's, raised by the hero's bounty
    void AddBounty(int player, int coin, bool own)
    {
        if (PlayerOf(player) is not { } p || !Plays(player)) return;
        if (!own) coin = coin * Numbers.OthersShare / 100;
        if (p.Champ.Length > 0) coin = coin * (100 + StatsOf(p).Bounty + LentBounty(p)) / 100;
        AddCoin(p, coin);
    }

    void AddCoin(HeroPlayer p, int coin)
    {
        if (coin == 0) return;
        p.Coin += coin;
        World.Emit(new CoinChanged(p.Player, p.Coin));
    }

    // ── the stats ──────────────────────────────────────────────────────────────────────────────────────────────────

    LeagueGoodDef Good(string key) => World.Registry!.Get<LeagueGoodDef>(key);

    LeagueItemDef Item(string key) => World.Registry!.Get<LeagueItemDef>(key);

    /// <summary>
    /// The stats of the player's hero without what is lent it for a time: the champ's at the hero's level, each good's in the bag,
    /// and for each worn item its two goods', its own and its effect's. Every champ has some: ask after the choice.
    /// </summary>
    public HeroStats StatsOf(HeroPlayer p)
    {
        var stats = (default(HeroStats) with { Regeneration = Numbers.Regeneration }).With(World.Registry!.Get<LeagueChampDef>(p.Champ)).At(LevelOf(p));
        foreach (string good in p.Bag) stats = stats.With(Good(good));
        foreach (string worn in p.Worn)
            if (worn.Length > 0) stats = stats.With(Good(Item(worn).First)).With(Good(Item(worn).Second)).With(Item(worn));
        foreach (var (effect, piece) in EffectsOf(p)) stats = piece.Worn(stats, effect);
        // a champ that fights at close quarters stays there: more reach from goods and items (gemstones, glasses) is for the
        // champs that shoot, and would otherwise make a swordsman shoot arrows
        int own = World.Registry!.Get<LeagueChampDef>(p.Champ).Range;
        return own <= 1 ? stats with { Range = own } : stats;
    }

    /// <summary>
    /// An ability's numbers for the player's hero: the definition's, its area as much wider as his items make it.
    /// </summary>
    public LeagueAbilityDef AbilityOf(string key, int player)
    {
        var def = World.Registry!.Get<LeagueAbilityDef>(key);
        return PlayerOf(player) is { Champ.Length: > 0 } p && StatsOf(p).Width is not 0 and var wider ? def.Widened(wider) : def;
    }

    // the effects of the worn items, by slot
    List<(LeagueEffectDef Effect, IItemEffect Piece)> EffectsOf(HeroPlayer p)
    {
        var effects = new List<(LeagueEffectDef, IItemEffect)>();
        foreach (string worn in p.Worn)
        {
            if (worn.Length == 0 || Item(worn).Effect.Length == 0) continue;
            var effect = World.Registry!.Get<LeagueEffectDef>(Item(worn).Effect);
            if (!World.Named.TryGet<IItemEffect>(HeroNames.Effects, effect.Piece, out var piece))
                throw new InvalidOperationException($"no effect {effect.Piece} is registered");
            effects.Add((effect, piece));
        }
        return effects;
    }

    // puts the player's stats on his living hero; more full life is life gained, less takes only what is above it
    void Equip(HeroPlayer p)
    {
        if (World.Settler(p.Hero) is not Hero hero) return;
        var stats = StatsOf(p);
        var lent = boosts.Where(b => b.Unit == hero.Id).ToList();
        int full = hero.MaxLife;
        hero.MaxLife = stats.Life;
        hero.Life = Math.Min(hero.MaxLife, hero.Life + Math.Max(0, stats.Life - full));
        hero.Armour = stats.Armour + lent.Sum(b => b.Armour);
        hero.SpeedPercent = stats.Speed + lent.Sum(b => b.Speed);
        (hero.Damage, hero.Range, hero.DodgePercent) = (stats.Damage, stats.Range, stats.Dodge);
        hero.AttackTicks = World.Registry!.Get<LeagueChampDef>(p.Champ).AttackTicks;
        if (hero.MaxLife != full) World.Emit(new LaneUnitLifeChanged(hero.Id, hero.Life, hero.MaxLife, EntityId.None));
        AnnounceStats(hero);
    }

    void AnnounceStats(Hero h) =>
        World.Emit(new HeroStatsChanged(h.Id, h.Owner, PlayerOf(h.Owner)?.Level ?? 1, h.MaxLife, h.Armour, h.Damage, h.Range, h.SpeedPercent));

    void AnnounceLoadout(HeroPlayer p) => World.Emit(new LoadoutChanged(p.Player, p.Bag.ToArray(), p.Worn.ToArray()));

    // ── the shop ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Whether the hero stands near enough to its team's shop to buy.
    /// </summary>
    public bool AtShop(Hero hero) => Lane.Point(LeagueNames.ShopPoint, hero.Team) is { } shop && HexGrid.Distance(hero.Cell, shop) <= Numbers.ShopReach;

    public CommandResult CanBuy(int player, string key)
    {
        if (HeroOf(player) is not { } hero) return NoHero;
        if (!AtShop(hero)) return CommandResult.Refused("not-at-shop");
        var p = PlayerOf(player)!;
        if (World.Registry!.TryGet<LeagueGoodDef>(key, out var good))
            return p.Coin < good.Price ? CommandResult.Refused("no-coin")
                : good.Consumable ? hero.Life >= hero.MaxLife ? CommandResult.Refused("full-life") : CommandResult.Ok
                : p.Bag.Count >= LeagueGoodDef.Bag ? CommandResult.Refused("bag-full") : CommandResult.Ok;
        if (World.Registry.TryGet<LeagueItemDef>(key, out var item))
            return WithoutGoodsOf(item, p.Bag) is null ? CommandResult.Refused("no-goods")
                : p.Coin < item.Price ? CommandResult.Refused("no-coin") : CommandResult.Ok;
        return CommandResult.Refused("no-ware");
    }

    public void Buy(int player, string key)
    {
        var p = PlayerOf(player)!;
        if (HeroOf(player) is { } hero) EndRecall(hero);
        if (World.Registry!.TryGet<LeagueGoodDef>(key, out var good))
        {
            AddCoin(p, -good.Price);
            if (good.Consumable)
            {
                HeroOf(player)!.Heal(good.Heal);
                return;
            }
            p.Bag.Add(key);
        }
        else
        {
            var item = Item(key);
            AddCoin(p, -item.Price);
            p.Bag = WithoutGoodsOf(item, p.Bag)!;
            p.Worn[(int)item.Slot] = key;
        }
        AnnounceLoadout(p);
        Equip(p);
    }

    // the bag without the item's two goods; null when one of them is not in it
    static List<string>? WithoutGoodsOf(LeagueItemDef item, List<string> bag)
    {
        var rest = bag.ToList();
        return rest.Remove(item.First) && rest.Remove(item.Second) ? rest : null;
    }
}
