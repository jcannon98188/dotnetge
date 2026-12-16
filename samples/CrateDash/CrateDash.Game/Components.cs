using DotNetGE.Ecs;
using DotNetGE.Input;
using DotNetGE.Net;

namespace CrateDash;

/// <summary>What the player is asking the Hero for this tick: the one Component the Input bridge, the network and a test all write, and the Hero System reads.</summary>
[Component]
public partial struct PlayerInput
{
    /// <summary>-1 for left, 0 for none, 1 for right.</summary>
    public int Move;

    /// <summary>Non-zero while the jump button is held.</summary>
    public int Jump;

    /// <summary>Non-zero once the restart button was pressed; the Hero System takes it and clears it.</summary>
    public int Restart;
}

/// <summary>The Hero a player drives, and the score of the round it is playing. Replicated, so a network client sees the score without running the rules.</summary>
[Component]
[Replicated]
public partial struct Hero
{
    /// <summary>Fixed Updates of the round so far.</summary>
    public int Ticks;

    /// <summary>The value of the crates collected.</summary>
    public int Collected;

    /// <summary>How many times the Hero jumped.</summary>
    public int Jumps;

    /// <summary>0 while the round is on, 1 when time is up.</summary>
    public int State;

    /// <summary>How many rounds the player has started over.</summary>
    public int Restarts;
}

/// <summary>A falling crate. It is worth <see cref="Value"/> to the Hero that touches it and goes away after <see cref="CrateRules.CrateLifeTicks"/> Fixed Updates if nobody does.</summary>
[Component]
public partial struct Crate
{
    /// <summary>Fixed Updates since it spawned.</summary>
    public int Age;

    /// <summary>What it scores.</summary>
    public int Value;
}

/// <summary>Drops a crate every <see cref="CrateRules.SpawnEveryTicks"/> Fixed Updates at a position from a seeded generator, so a run is the same every time.</summary>
[Component]
public partial struct Spawner
{
    /// <summary>The generator state.</summary>
    public uint Seed;

    /// <summary>Fixed Updates until the next crate.</summary>
    public int Countdown;

    /// <summary>How many crates have dropped.</summary>
    public int Spawned;
}

/// <summary>What to draw for an Entity: a box at a position. The Systems keep it in step with the physics pose; it is replicated, so a network client draws the Server's world.</summary>
[Component]
[Replicated]
public partial struct Visual
{
    /// <summary>The centre in world units, Y up.</summary>
    public float X;

    /// <summary>The centre in world units, Y up.</summary>
    public float Y;

    /// <summary>Half the width.</summary>
    public float HalfWidth;

    /// <summary>Half the height.</summary>
    public float HalfHeight;

    /// <summary>One of <see cref="VisualKind"/>.</summary>
    public int Kind;
}

/// <summary>What a <see cref="Visual"/> shows.</summary>
public static class VisualKind
{
    /// <summary>The ground and the walls.</summary>
    public const int Wall = 0;

    /// <summary>The Hero.</summary>
    public const int Hero = 1;

    /// <summary>A crate.</summary>
    public const int Crate = 2;
}

/// <summary>What the player can do, with the default Bindings in <see cref="CrateDashBindings"/>.</summary>
[ActionMap("Play")]
[Axis1DAction("Move")]
[ButtonAction("Jump")]
[ButtonAction("Restart")]
public static partial class Play
{
}

/// <summary>A Client's request to the Server, sent every Frame by a network client: what its player is holding down.</summary>
[NetMessage]
public partial struct DriveRequest
{
    /// <summary>-1, 0 or 1.</summary>
    public int Move;

    /// <summary>Non-zero while jump is held.</summary>
    public int Jump;

    /// <summary>Non-zero to start the round over.</summary>
    public int Restart;
}
