using DotNetGE.Ecs;
using DotNetGE.Physics;
using DotNetGE.Physics2D;
using DotNetGE.Systems;

namespace Stress2D;

/// <summary>
/// The Systems of the stress demo (ADR 0004, ADR 0044): every sprite of the swarm moves and animates every Fixed Update, bouncing off the edges of the view, and the physics step is one System of this module
/// (so a reload takes the step with it). Nothing here reads the clock or a generator but the Ladder's: a Recording of the Game replays the same World on every host. No System allocates once the ladder has stopped adding to the World.
/// </summary>
public static class StressRules
{
    /// <summary>The Fixed Update rate of the Game.</summary>
    public const int Hz = 50;

    /// <summary>Half the width of the view the swarm flies in, in world units (a 16 by 9 view of 32 by 18 units).</summary>
    public const float HalfWidth = 16f;

    /// <summary>Half the height of the view, in world units.</summary>
    public const float HalfHeight = 9f;

    /// <summary>How many images the flipbook has.</summary>
    public const int FlipbookFrames = 4;

    /// <summary>Fixed Updates a flipbook frame is shown for.</summary>
    public const int FlipbookTicks = 5;

    /// <summary>How many tints the balls of the pile have.</summary>
    public const int BallTints = 3;

    /// <summary>The radius of a ball of the pile, in world units.</summary>
    public const float BallRadius = 0.2f;

    /// <summary>Moves a sprite, bounces it off the edges and turns its flipbook.</summary>
    [System(Phase.FixedUpdate)]
    public static void Fly(ref Swarmer swarmer)
    {
        swarmer.X += swarmer.VX;
        swarmer.Y += swarmer.VY;
        if (swarmer.X > HalfWidth)
        {
            swarmer.X = HalfWidth;
            swarmer.VX = -swarmer.VX;
        }
        else if (swarmer.X < -HalfWidth)
        {
            swarmer.X = -HalfWidth;
            swarmer.VX = -swarmer.VX;
        }

        if (swarmer.Y > HalfHeight)
        {
            swarmer.Y = HalfHeight;
            swarmer.VY = -swarmer.VY;
        }
        else if (swarmer.Y < -HalfHeight)
        {
            swarmer.Y = -HalfHeight;
            swarmer.VY = -swarmer.VY;
        }

        if (++swarmer.Clock >= FlipbookTicks)
        {
            swarmer.Clock = 0;
            swarmer.Frame = (swarmer.Frame + 1) % FlipbookFrames;
        }
    }

    /// <summary>The physics step, as a System of this module: one step per Fixed Update, after the control Systems.</summary>
    [System(Phase.FixedUpdate)]
    [InSet(PhysicsSystemSets.Step2D)]
    public static void Physics(World world) => PhysicsSystems2D.Step.Run(world, null);
}
