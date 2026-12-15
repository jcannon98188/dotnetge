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

    /// <summary>
    /// Where the Game's Content Packs live (ADR 0017). When it is set the Game creates an <see cref="DotNetGE.Assets.AssetService"/> over it, mounts it and pumps it at the
    /// start of every Frame; when it is null the Game has no Asset Service. A Platform Layer or a test supplies the area; the engine never opens a content path itself.
    /// </summary>
    [UnstableApi]
    public DotNetGE.Assets.IContentArea? ContentArea { get; set; }

    /// <summary>How much loading work one Frame's pump may do; null means the defaults. Used only with <see cref="ContentArea"/>.</summary>
    [UnstableApi]
    public DotNetGE.Assets.AssetBudget? AssetBudget { get; set; }

    /// <summary>The build id the Game was built for. Content Packs of another build are refused; null accepts whichever build the area holds. Used only with <see cref="ContentArea"/>.</summary>
    [UnstableApi]
    public ulong? ExpectedContentBuildId { get; set; }

    /// <summary>How the Game's Input Service routes input: how many Local Players there are, whether a device joins by a press, where Binding Overrides are stored. Null means the defaults.</summary>
    [UnstableApi]
    public DotNetGE.Input.InputOptions? Input { get; set; }

    /// <summary>
    /// The Components of the game (for generated Components, <c>GeneratedComponents.All</c>). With <see cref="ContentArea"/> also set, the Game creates a <see cref="DotNetGE.Scenes.SceneService"/> that loads Scene Assets
    /// against them (ADR 0023); without both there is no Scene Service. Spawning a Scene that is already loaded needs neither.
    /// </summary>
    [UnstableApi]
    public System.Collections.Generic.IReadOnlyList<DotNetGE.Ecs.ComponentDescriptor>? Components { get; set; }
}
