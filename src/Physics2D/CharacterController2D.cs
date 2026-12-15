using System;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Physics;

namespace DotNetGE.Physics2D;

/// <summary>What <see cref="CharacterController2D.Move"/> did.</summary>
public readonly struct CharacterMove2D
{
    /// <summary>Creates a result.</summary>
    public CharacterMove2D(Vector2 position, Vector2 velocity, bool onGround, Vector2 groundNormal, Entity ground, int planeCount)
    {
        Position = position;
        Velocity = velocity;
        OnGround = onGround;
        GroundNormal = groundNormal;
        Ground = ground;
        PlaneCount = planeCount;
    }

    /// <summary>The centre of the character after the move.</summary>
    public Vector2 Position { get; }

    /// <summary>The velocity left after sliding along what the character touched: the part into a wall or the floor is removed.</summary>
    public Vector2 Velocity { get; }

    /// <summary>True when the character touches a surface that is flat enough to stand on.</summary>
    public bool OnGround { get; }

    /// <summary>The normal of the supporting surface; the zero vector when <see cref="OnGround"/> is false.</summary>
    public Vector2 GroundNormal { get; }

    /// <summary>The Body Entity of the supporting surface; the null Entity when <see cref="OnGround"/> is false.</summary>
    public Entity Ground { get; }

    /// <summary>How many collision planes the final position touches.</summary>
    public int PlaneCount { get; }
}

/// <summary>
/// A kinematic character mover (ADR 0019): a vertical capsule that is moved by casts and collision planes instead of forces, as Box2D's mover does. It is a query,
/// not a Body: the caller keeps the character's position (usually in a <see cref="Pose2D"/> of a kinematic Body or of a plain Entity) and applies the result. It sees
/// the Physics Scene as the last Fixed Update left it.
/// </summary>
public static class CharacterController2D
{
    private const int MaxPlanes = 32;
    private const int Iterations = 5;
    private const float MinimumMove = 0.001f;

    /// <summary>
    /// Moves a capsule character from <paramref name="position"/> by <paramref name="velocity"/> times <paramref name="deltaSeconds"/>, sliding along and stopping at what is in the way.
    /// </summary>
    /// <param name="world">The World with the Physics Scene to collide with.</param>
    /// <param name="position">The centre of the capsule.</param>
    /// <param name="velocity">The desired velocity in metres per second.</param>
    /// <param name="deltaSeconds">The time to move for.</param>
    /// <param name="halfLength">Half the length of the capsule's axis (0 makes the character a circle).</param>
    /// <param name="radius">The capsule radius.</param>
    /// <param name="filter">What the character collides with; a Collider is accepted when its categories meet the filter's mask and its mask meets the filter's categories.</param>
    /// <param name="minimumGroundNormalY">The smallest Y component of a surface normal that counts as ground; 0.7 is about 45 degrees.</param>
    public static CharacterMove2D Move(World world, Vector2 position, Vector2 velocity, float deltaSeconds, float halfLength, float radius, CollisionFilter filter, float minimumGroundNormalY = 0.7f)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentOutOfRangeException.ThrowIfLessThan(halfLength, 0f);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(radius, 0f);
        var scene = PhysicsScene2D.For(world);
        var engine = scene.Engine(world);
        var target = position + (velocity * deltaSeconds);
        var current = position;
        var raw = new MoverPlane2D[MaxPlanes];
        var planes = new CollisionPlane[MaxPlanes];
        var planeCount = 0;

        for (var iteration = 0; iteration < Iterations; iteration++)
        {
            planeCount = Collect(engine, current, halfLength, radius, filter, raw, planes);
            var wanted = target - current;
            var solved = MoverFunctions.SolvePlanes(new Vec2(wanted.X, wanted.Y), planes, planeCount);
            var translation = new Vector2(solved.Translation.X, solved.Translation.Y);
            var fraction = engine.CastMover(current - new Vector2(0f, halfLength), current + new Vector2(0f, halfLength), radius, translation, filter);
            var moved = translation * fraction;
            current += moved;
            if (moved.Length() < MinimumMove)
            {
                break;
            }
        }

        // Solving against what is still wanted marks (through each plane's push) the planes the character presses into; only those clip the velocity.
        planeCount = Collect(engine, current, halfLength, radius, filter, raw, planes);
        var remaining = target - current;
        MoverFunctions.SolvePlanes(new Vec2(remaining.X, remaining.Y), planes, planeCount);
        var clipped = MoverFunctions.ClipVector(new Vec2(velocity.X, velocity.Y), planes, planeCount);
        var ground = default(Entity);
        var groundNormal = Vector2.Zero;
        var onGround = false;
        for (var i = 0; i < planeCount; i++)
        {
            if (raw[i].Normal.Y >= minimumGroundNormalY && (!onGround || raw[i].Normal.Y > groundNormal.Y))
            {
                onGround = true;
                groundNormal = raw[i].Normal;
                ground = scene.BodyOfCollider(PhysicsScene2D.EntityOf(raw[i].UserData));
            }
        }

        return new CharacterMove2D(current, new Vector2(clipped.X, clipped.Y), onGround, groundNormal, ground, planeCount);
    }

    private static int Collect(PhysicsWorld2D engine, Vector2 centre, float halfLength, float radius, CollisionFilter filter, MoverPlane2D[] raw, CollisionPlane[] planes)
    {
        var count = engine.CollideMover(centre - new Vector2(0f, halfLength), centre + new Vector2(0f, halfLength), radius, filter, raw);
        for (var i = 0; i < count; i++)
        {
            planes[i] = new CollisionPlane
            {
                Plane = new Plane { Normal = new Vec2(raw[i].Normal.X, raw[i].Normal.Y), Offset = raw[i].Separation },
                PushLimit = raw[i].PushLimit,
                Push = 0f,
                ClipVelocity = raw[i].ClipVelocity,
            };
        }

        return count;
    }
}
