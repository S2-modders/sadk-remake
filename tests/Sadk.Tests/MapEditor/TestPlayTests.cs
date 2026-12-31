using Core.Game.Rendering;
using Core.MapEditor;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The match a test play starts (F5; docs/remake/map-editor.md §8).
/// </summary>
public sealed class TestPlayTests
{
    [Fact]
    public void TheLocalPlayerIsAGodAndSeesTheWholeMap()
    {
        const string slots = "human:bavarians,computer:egyptians,closed";
        var p = IntentParams.Create<MatchParams>(Intent.Parse(TestPlayMaps.MatchIntent("maps/Goldtal & Süd.sadkmap", slots)));

        Assert.Equal(("maps/Goldtal & Süd.sadkmap", slots), (p.Map, p.Slots));
        Assert.True(p.Reveal);
        MatchSlot[] seats = [new(SlotKind.LocalHuman), new(SlotKind.Computer)];
        Assert.Equal([0], MatchSetups.GodPlayers(p.God, seats));
    }
}
