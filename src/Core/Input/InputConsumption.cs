using System;

namespace DotNetGE.Input;

/// <summary>
/// Looks at a Frame's Input Batch before the Game does and marks the events the GUI takes (ADR 0012, ADR 0031). Called once per Frame at the start of the Input Phase, before the Input Service
/// routes the Batch, so a consumed press never reaches the Game, nor does its release. The Batch itself is never changed: the router only fills the <paramref name="consumption"/> overlay.
/// </summary>
/// <param name="batch">The Frame's Input Batch.</param>
/// <param name="consumption">The overlay: one flag per event of the Batch, all clear to begin with.</param>
[UnstableApi]
public delegate void InputRouter(in DotNetGE.Hosting.InputBatch batch, InputConsumption consumption);

/// <summary>
/// The per-Frame consumed overlay over an Input Batch (ADR 0012, ADR 0031): one flag per event, by the event's index in the Batch. A press that is consumed hides the press and its release from
/// the Game; a wheel event that is consumed is not read by the Game; a release is never consumed for a control the Game already holds, whatever the overlay says.
/// </summary>
[UnstableApi]
public sealed class InputConsumption
{
    private bool[] _flags = [];

    /// <summary>The number of events of the Batch the overlay covers.</summary>
    public int Count { get; private set; }

    /// <summary>True when the event at <paramref name="eventIndex"/> has been consumed.</summary>
    public bool IsConsumed(int eventIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(eventIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(eventIndex, Count);
        return _flags[eventIndex];
    }

    /// <summary>Marks the event at <paramref name="eventIndex"/> consumed.</summary>
    public void Consume(int eventIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(eventIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(eventIndex, Count);
        _flags[eventIndex] = true;
    }

    internal void Reset(int count)
    {
        if (_flags.Length < count)
        {
            _flags = new bool[Math.Max(count, _flags.Length * 2)];
        }
        else
        {
            Array.Clear(_flags, 0, Count);
        }

        Count = count;
    }
}
