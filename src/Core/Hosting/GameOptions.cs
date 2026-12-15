using System;
using DotNetGE.Systems;

namespace DotNetGE.Hosting;

/// <summary>How a <see cref="Game"/> steps time and runs its Systems.</summary>
public sealed class GameOptions
{
    /// <summary>The default Fixed Update rate in Hz.</summary>
    public const int DefaultFixedUpdatesPerSecond = 60;

    /// <summary>The default cap on Fixed Updates in one Frame.</summary>
    public const int DefaultMaxFixedUpdatesPerFrame = 5;

    private int _fixedUpdatesPerSecond = DefaultFixedUpdatesPerSecond;
    private int _maxFixedUpdatesPerFrame = DefaultMaxFixedUpdatesPerFrame;

    /// <summary>
    /// The Fixed Update rate in Hz, a whole number from 1 to 1000 (default 60). Whole rates keep the accumulator exact: a second of
    /// elapsed time is always exactly this many Fixed Updates.
    /// </summary>
    public int FixedUpdatesPerSecond
    {
        get => _fixedUpdatesPerSecond;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(value, 1000);
            _fixedUpdatesPerSecond = value;
        }
    }

    /// <summary>
    /// The most Fixed Updates one Frame may run (default 5, at least 1). When a Frame owes more, the Game runs this many and drops the
    /// rest of the whole steps it owed, so a stall or a throttled device slows the Game instead of spiralling.
    /// </summary>
    public int MaxFixedUpdatesPerFrame
    {
        get => _maxFixedUpdatesPerFrame;
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxFixedUpdatesPerFrame = value;
        }
    }

    /// <summary>The executor every World's Schedule runs with; null means <see cref="SystemExecutors.Default"/>. The result is the serial result whichever runs.</summary>
    public ISystemExecutor? Executor { get; set; }
}
