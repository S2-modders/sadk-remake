namespace Sadk.Engine.Simulation;

/// <summary>
/// A float of the simulation's state as the bits the state hash and a save hold: its own, and one pattern for every NaN. An
/// invalid operation (<c>0/0</c>) gives a NaN with its sign set on x86 and without it on ARM, so the raw bits of an equal state
/// would differ between the machines of a match. The pattern is the x86's, the one the original writes.
/// </summary>
static class StateFloat
{
    const uint NaNBits = 0xFFC00000;

    public static uint Bits(float v) => float.IsNaN(v) ? NaNBits : BitConverter.SingleToUInt32Bits(v);
}
