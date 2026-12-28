using Core.Game.Rendering;
using Core.Game.Rendering.FogOfWar;
using Godot;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;

namespace League.Client.Depth;

/// <summary>
/// What the screen shows of a hero's recall and levels in the world (<see cref="HeroMarks"/>) and of a ward's sight
/// (<see cref="WardSight"/>): a match part and a service of the map of their own, beside <see cref="LeagueClient"/>'s.
/// </summary>
public sealed class DepthClient : IClientMod
{
    // written by the match's part, read by the map's exploration source, which is made anew whenever a map is shown
    readonly WardLight light = new();

    public void OnLoad(ModContext ctx)
    {
        ctx.Register(MapServices.Registry, "league.wardSight", MapServices.Of<IExplorationSource>((_, own) => new WardSight(own, light)));
        ctx.Register(MatchParts.Registry, "league.depth", Install);
    }

    public void OnUnload(ModContext ctx) { }

    IDisposable Install(MatchContext c)
    {
        var marks = new HeroMarks(c);
        c.Renderer.AddChild(marks);
        int sight = c.Registry is { } r && r.TryGet<LeagueHeroRulesDef>(HeroNames.Rules, out var rules) ? rules.WardSight : 0;
        var records = c.Events.OnRecord("league.depth", Take, LeagueClient.Id);
        // a loaded match's recalls under way
        for (int p = 0; p < LeagueNames.Teams; p++)
        {
            int player = p;
            c.Ask(new HeroQuery(player), s =>
            {
                if (s is { HomeAtTick: > 0 }) marks.Recall(s.Hero, player, s.HomeAtTick, c.Clock.Tick, s.RecallTicks);
            });
        }
        return new Undo(() =>
        {
            records.Dispose();
            light.Clear();
            if (GodotObject.IsInstanceValid(marks)) marks.QueueFree();
        });

        void Take(TickRecord record)
        {
            foreach (var e in record.Events.Span)
                switch (e)
                {
                    case HeroRecalls recall:
                        marks.Recall(recall.Hero, recall.Player, recall.HomeAtTick, record.Tick);
                        break;
                    case HeroLevelled levelled:
                        marks.LevelUp(levelled.Hero);
                        break;
                    // before the frame's map changes are drawn: the simulation announces the changed sight in the same record
                    case WardChanged ward when ward.Player == c.Local:
                        light.Change(ward, sight);
                        break;
                }
        }
    }

    sealed class Undo(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
}
