using Core.Game.Rendering.Minimap;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Session;

namespace League.Client;

/// <summary>
/// The minimap's territory part, not shown on the lane: the two players' territories would paint each half of the map in its
/// owner's colour, under which the lane's own marks (<see cref="LaneMinimap"/>) are hard to see, and territory means nothing
/// in this mode. On every other map it is the part below, unchanged.
/// </summary>
sealed class LaneTerritory(IMinimapContributor below) : IMinimapContributor
{
    MinimapContext? minimap;
    Control? control;
    StandingQuery<LaneFacts>? lane;
    bool hidden;

    public Control? Build(MinimapContext minimap)
    {
        this.minimap = minimap;
        lane = null;
        hidden = false;
        return control = below.Build(minimap);
    }

    public bool Ready => below.Ready;

    public void Note(SimEvent e) => below.Note(e);

    public void Capture() => below.Capture();

    public void Flush() => below.Flush();

    public void SourceChanged() => below.SourceChanged();

    // asked once per minimap
    void Ask(IMatchHost host) => lane = host.Watch(new LaneQuery());

    [HotPath]
    public void Process(double delta)
    {
        below.Process(delta);
        if (hidden || control is null || minimap?.Host is not { } host) return;
        if (lane is null) Ask(host);
        if (!host.TryAnswer(lane!, out var facts) || !facts.HasLane) return;
        hidden = true;
        control.Visible = false;
    }
}
