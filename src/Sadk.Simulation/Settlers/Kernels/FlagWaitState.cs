namespace Core.Game.Settlers.Kernels;

/// <summary>
/// Where a settler stands in a flag's queue for a ship (<c>SettlerMovement +0x1cc</c>, the machine of
/// <c>SettlerMovement::Update</c> S 00658140; settlers-jobs.md §3.8.5, §3.8.6). A save holds the number as an <c>Int32</c>;
/// no code of the original writes 1. What the queue does is <see cref="IFlagQueue"/>'s.
/// [decision: closed — format: the original's numbers, in a save and in the state hash]
/// </summary>
public enum FlagWaitState
{
    /// <summary>
    /// In no queue.
    /// </summary>
    None = 0,

    /// <summary>
    /// On the flag, its ticks counted (<c>BeginWaitAtFlag</c> S 006571e0).
    /// </summary>
    Queued = 2,

    /// <summary>
    /// At a parking spot beside the flag, or on its way there and back (<c>NMovie::WaitForShip</c>; S 006581fb).
    /// </summary>
    Parked = 3,

    /// <summary>
    /// Aboard a ship (<c>EnterShip</c> S 00657cd0).
    /// </summary>
    Aboard = 4,

    /// <summary>
    /// Its way changed: back from the parking spot to the cell grid (<c>NMovie::ReturnToLogicGrid</c>; S 00658291).
    /// </summary>
    LeavingSpot = 5,

    /// <summary>
    /// On its way back to the flag's cell, where it leaves the queue (S 006582d2, S 006582f6).
    /// </summary>
    ReturningToFlag = 6,

    /// <summary>
    /// The wait is over: called aboard, on the flag again (S 006582bc, <c>RecallFromParkingCell</c> S 00657330).
    /// </summary>
    Done = 7,
}
