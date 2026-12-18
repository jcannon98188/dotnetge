using DotNetGE.Ecs;
using DotNetGE.Input;

namespace Stress3D;

/// <summary>
/// One still piece of the scene: a rigid solid or a patch of foliage, standing where <see cref="Layout"/> puts prop <see cref="Index"/>. The Systems create props as the level rises and
/// destroy the highest-numbered ones as it falls, so at any level the props are exactly those numbered below <see cref="Levels.Props"/>. A prop carries what the Presenter needs to draw
/// it, so the Presenter reads this Component and nothing else.
/// </summary>
[Component]
public partial struct Prop
{
    /// <summary>Its number, from 0; <see cref="Layout"/> derives everything else from it.</summary>
    public int Index;

    /// <summary>The mesh it is drawn with: 0 to 2 are rigid solids and <see cref="Levels.FoliageKind"/> is foliage.</summary>
    public int Kind;

    /// <summary>Its position on the ground, in metres.</summary>
    public float X;

    /// <summary>Its position on the ground, in metres.</summary>
    public float Z;

    /// <summary>Its turn about the vertical, in radians.</summary>
    public float Yaw;

    /// <summary>Its uniform scale.</summary>
    public float Scale;
}

/// <summary>
/// One character of the crowd: it walks in straight lines along the eight compass directions, picks a new one now and then from its own seeded generator and turns back at the edge of the
/// arena. The Presenter poses its skeleton from the Frame count and its <see cref="Index"/>, so the walk cycle is not state of the World.
/// </summary>
[Component]
public partial struct Walker
{
    /// <summary>Its number, from 0: the crowd at a level is the walkers numbered below <see cref="Levels.Characters"/>.</summary>
    public int Index;

    /// <summary>Its position on the ground, in metres.</summary>
    public float X;

    /// <summary>Its position on the ground, in metres.</summary>
    public float Z;

    /// <summary>Which of the eight compass directions it walks in: 0 is +X and each step is an eighth of a turn toward +Z.</summary>
    public int Direction;

    /// <summary>Fixed Updates until it picks a new direction.</summary>
    public int Countdown;

    /// <summary>Its generator state.</summary>
    public uint Seed;
}

/// <summary>What the Game knows about the session: the level it is on, how many props and characters it has built, and the clock the Presenter's camera and walk cycles follow. A Resource, so it is in the World, its Snapshots and its hash.</summary>
[Resource]
public partial struct Stage
{
    /// <summary>The level, <c>0..Levels.Highest</c>.</summary>
    public int Level;

    /// <summary>How many props the Systems have asked for so far; the Presenter redraws its list when this changes.</summary>
    public int PropsBuilt;

    /// <summary>How many characters the Systems have asked for so far.</summary>
    public int WalkersBuilt;

    /// <summary>How many times the level changed.</summary>
    public int Changes;

    /// <summary>Fixed Updates since the start.</summary>
    public int Tick;

    /// <summary>How far the camera has gone round the arena, in radians; it only ever grows by <see cref="StressRules.OrbitPerTick"/>.</summary>
    public float Orbit;
}

/// <summary>A request to change the level, which the host writes from the player's Actions (or from <see cref="StressHost.RequestLevel"/>) and the rules take and clear.</summary>
[Resource]
public partial struct StressInput
{
    /// <summary>0 for no request, otherwise the level asked for plus one.</summary>
    public int Wanted;
}

/// <summary>What the player can do, with the default Bindings in <see cref="StressBindings"/>.</summary>
[ActionMap("Controls")]
[ButtonAction("ScaleUp")]
[ButtonAction("ScaleDown")]
public static partial class Controls
{
}
