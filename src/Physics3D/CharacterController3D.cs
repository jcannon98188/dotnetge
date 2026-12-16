using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Physics;

namespace DotNetGE.Physics3D;

/// <summary>What <see cref="CharacterController3D.Move"/> did.</summary>
public readonly struct CharacterMove3D
{
    /// <summary>Creates a result.</summary>
    public CharacterMove3D(Vector3 position, Vector3 velocity, bool onGround, Vector3 groundNormal, Entity ground, int planeCount)
    {
        Position = position;
        Velocity = velocity;
        OnGround = onGround;
        GroundNormal = groundNormal;
        Ground = ground;
        PlaneCount = planeCount;
    }

    /// <summary>The centre of the character after the move.</summary>
    public Vector3 Position { get; }

    /// <summary>The velocity left after sliding along what the character touched: the part into a wall or the floor is removed.</summary>
    public Vector3 Velocity { get; }

    /// <summary>True when the character touches a surface that is flat enough to stand on.</summary>
    public bool OnGround { get; }

    /// <summary>The normal of the supporting surface; the zero vector when <see cref="OnGround"/> is false.</summary>
    public Vector3 GroundNormal { get; }

    /// <summary>The Body Entity of the supporting surface; the null Entity when <see cref="OnGround"/> is false.</summary>
    public Entity Ground { get; }

    /// <summary>How many collision planes the final position touches.</summary>
    public int PlaneCount { get; }
}

/// <summary>
/// A kinematic character mover (ADR 0019): a vertical capsule that is moved by casts and collision planes instead of forces. It is a query, not a Body: the caller keeps
/// the character's position (usually in a <see cref="Pose3D"/> of a kinematic Body or of a plain Entity) and applies the result. It sees the Physics Scene as the last
/// Fixed Update left it. The character slides along walls and slopes, stops at ceilings, and stands on ground that is not steeper than the limit.
/// </summary>
public static class CharacterController3D
{
    private const int Iterations = 5;
    private const int MaxPlanes = 32;
    private const float MinimumMove = 0.001f;

    /// <summary>The distance a surface is felt from: planes further away than this do not hold the character back.</summary>
    private const float PlaneDistance = 0.05f;

    /// <summary>The gap the character keeps from the surfaces it pushes against, so it does not jitter on them.</summary>
    private const float Slop = 0.005f;

    /// <summary>
    /// Moves a capsule character from <paramref name="position"/> by <paramref name="velocity"/> times <paramref name="deltaSeconds"/>, sliding along and stopping at what is in the way.
    /// </summary>
    /// <param name="world">The World with the Physics Scene to collide with.</param>
    /// <param name="position">The centre of the capsule.</param>
    /// <param name="velocity">The desired velocity in metres per second.</param>
    /// <param name="deltaSeconds">The time to move for.</param>
    /// <param name="halfHeight">Half the length of the capsule's straight part (0 makes the character a ball); the capsule stands along Y.</param>
    /// <param name="radius">The capsule radius.</param>
    /// <param name="filter">What the character collides with; a Collider is accepted when its categories meet the filter's mask and its mask meets the filter's categories.</param>
    /// <param name="minimumGroundNormalY">The smallest Y component of a surface normal that counts as ground; 0.7 is about 45 degrees.</param>
    public static CharacterMove3D Move(World world, Vector3 position, Vector3 velocity, float deltaSeconds, float halfHeight, float radius, CollisionFilter filter, float minimumGroundNormalY = 0.7f)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentOutOfRangeException.ThrowIfLessThan(halfHeight, 0f);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(radius, 0f);
        var scene = PhysicsScene3D.For(world);
        var engine = scene.Engine(world);
        var capsule = new CapsuleShape3D(halfHeight, radius);
        var target = position + (velocity * deltaSeconds);
        var current = position;
        var solver = new Plane3D[MaxPlanes];

        for (var iteration = 0; iteration < Iterations; iteration++)
        {
            var count = Collect(scene, world, capsule, current, filter, solver);
            var solved = SolvePlanes(target - current, solver, count);
            if (!engine.CastShape(capsule, new Xf(current, Quaternion.Identity), solved, filter, out var hit))
            {
                current += solved;
                break;
            }

            var moved = solved * hit.Fraction;
            current += moved;
            if (Jm.Length(moved) < MinimumMove)
            {
                break;
            }
        }

        // Solving against what is still wanted marks (through each plane's push) the planes the character presses into; only those clip the velocity.
        var final = Collect(scene, world, capsule, current, filter, solver);
        SolvePlanes(target - current, solver, final);
        var clipped = velocity;
        for (var i = 0; i < final; i++)
        {
            if (solver[i].Push != 0f)
            {
                clipped -= solver[i].Normal * MathF.Min(0f, Jm.Dot(clipped, solver[i].Normal));
            }
        }

        var ground = default(Entity);
        var groundNormal = Vector3.Zero;
        var onGround = false;
        for (var i = 0; i < final; i++)
        {
            if (solver[i].Normal.Y >= minimumGroundNormalY && (!onGround || solver[i].Normal.Y > groundNormal.Y))
            {
                onGround = true;
                groundNormal = solver[i].Normal;
                ground = scene.BodyOfCollider(PhysicsScene3D.EntityOf(solver[i].UserData));
            }
        }

        return new CharacterMove3D(current, clipped, onGround, groundNormal, ground, final);
    }

    private static int Collect(PhysicsScene3D scene, World world, CapsuleShape3D capsule, Vector3 center, CollisionFilter filter, Plane3D[] planes)
    {
        var found = scene.CollectPlanes(world, capsule, center, PlaneDistance, filter);
        var count = Math.Min(found.Count, planes.Length);
        for (var i = 0; i < count; i++)
        {
            planes[i] = new Plane3D(found[i].Normal, found[i].Separation, found[i].Shape.UserData);
        }

        return count;
    }

    /// <summary>
    /// The movement closest to <paramref name="wanted"/> that stays out of every plane (with a small gap): each plane in turn pushes the movement out along its normal, until no
    /// plane pushes any more. The accumulated push of each plane is left in the array.
    /// </summary>
    private static Vector3 SolvePlanes(Vector3 wanted, Plane3D[] planes, int count)
    {
        for (var i = 0; i < count; i++)
        {
            planes[i].Push = 0f;
        }

        var delta = wanted;
        for (var iteration = 0; iteration < 20; iteration++)
        {
            var total = 0f;
            for (var i = 0; i < count; i++)
            {
                var separation = Jm.Dot(planes[i].Normal, delta) + planes[i].Offset + Slop;
                var push = -separation;
                var accumulated = planes[i].Push;
                planes[i].Push = MathF.Max(accumulated + push, 0f);
                push = planes[i].Push - accumulated;
                delta += planes[i].Normal * push;
                total += MathF.Abs(push);
            }

            if (total < Slop)
            {
                break;
            }
        }

        return delta;
    }

    private struct Plane3D
    {
        public Vector3 Normal;
        public float Offset;
        public long UserData;
        public float Push;

        public Plane3D(Vector3 normal, float offset, long userData)
        {
            Normal = normal;
            Offset = offset;
            UserData = userData;
            Push = 0f;
        }
    }
}
