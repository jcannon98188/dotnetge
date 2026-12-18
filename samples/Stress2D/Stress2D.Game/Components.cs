using DotNetGE.Ecs;

namespace Stress2D;

/// <summary>One of the thousands of animated sprites: a position and a velocity (world units, and units a Fixed Update), the flipbook frame it shows and the clock of that flipbook.</summary>
[Component]
public partial struct Swarmer
{
    /// <summary>The centre in world units, Y up.</summary>
    public float X;

    /// <summary>The centre in world units, Y up.</summary>
    public float Y;

    /// <summary>World units a Fixed Update along x.</summary>
    public float VX;

    /// <summary>World units a Fixed Update along y.</summary>
    public float VY;

    /// <summary>Which of the <see cref="StressRules.FlipbookFrames"/> images it shows.</summary>
    public int Frame;

    /// <summary>Fixed Updates since the frame last changed.</summary>
    public int Clock;
}

/// <summary>Marks a physics body of the pile: a dynamic circle that the physics section of the demo drops into the arena.</summary>
[Component]
public partial struct Ball
{
    /// <summary>Which tint the ball is drawn with (0 to <see cref="StressRules.BallTints"/> minus one).</summary>
    public int Tint;
}

/// <summary>
/// The ladder's one state, on one Entity: which step the demo is on, how many Fixed Updates it has spent there, how many sprites and bodies exist so far and the generator the next of them are placed by.
/// Everything that decides what the World holds is in here, so a Recording of the Game replays the same World.
/// </summary>
[Component]
public partial struct Ladder
{
    /// <summary>The index into the options' steps.</summary>
    public int Step;

    /// <summary>Fixed Updates spent on the step.</summary>
    public int Ticks;

    /// <summary>Sprites that exist.</summary>
    public int Sprites;

    /// <summary>Physics bodies of the pile that exist.</summary>
    public int Bodies;

    /// <summary>The state of the placement generator.</summary>
    public uint Seed;

    /// <summary>Non-zero once the last step has had its time: the demo has shown everything it has.</summary>
    public int Finished;
}
