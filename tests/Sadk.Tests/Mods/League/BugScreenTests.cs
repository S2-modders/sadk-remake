using Core.Game.Rendering;
using Core.Game.Rendering.FogOfWar;
using League;
using League.Client.Depth;
using League.Client.Orders;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Mods.League;

/// <summary>
/// Smaller defects of the screen, as far as they show without Godot.
/// </summary>
public sealed class BugScreenTests
{
    // nobody has explored anything
    sealed class Dark : IExplorationSource
    {
        public bool IsExplored(int x, int y) => false;

        public bool Follows(int player) => player == 0;
    }

    /// <summary>
    /// The fog's blocks, which hide the trees and stones, are hidden again when a ward goes.
    /// </summary>
    [Fact]
    public void TheFogHidesAgainWhatAWardShowed()
    {
        var light = new WardLight();
        var sight = new WardSight(new Dark(), light);
        var grid = new FogOfWarGrid(64, 64);
        grid.Rebuild(sight.IsExplored);
        Assert.Equal(0, grid.RevealedBlocks);
        light.Change(new WardChanged(new(5), 0, new(30, 30), true), 9);
        grid.Update(sight.IsExplored, new GridRect(20, 20, 40, 40));
        Assert.True(grid.IsBlockRevealed(30, 30) && grid.IsExplored(30, 30));
        light.Change(new WardChanged(new(5), 0, new(30, 30), false), 9);
        grid.Update(sight.IsExplored, new GridRect(20, 20, 40, 40));
        Assert.False(grid.IsExplored(30, 30));
        Assert.Equal(0, grid.RevealedBlocks);
    }

    /// <summary>
    /// The shop takes P from the base game's pause: the mode has the pause on a key of its own, and no key does two things.
    /// </summary>
    [Fact]
    public void ThePauseHasAKeyBesideTheShops()
    {
        Assert.Contains(HeroOrders.Keys, k => k.Action == HeroOrders.Pause);
        Assert.Equal(HeroOrders.Keys.Count, HeroOrders.Keys.Select(k => k.Key).Distinct().Count());
    }
}
