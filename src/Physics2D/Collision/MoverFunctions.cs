// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of src/mover.c (character mover plane solver).

using System;
using static DotNetGE.Physics2D.MathFunctions;

namespace DotNetGE.Physics2D;

/// <summary>Character mover plane solver (b2SolvePlanes, b2ClipVector).</summary>
internal static class MoverFunctions
{
    /// <summary>
    /// Solves the position of a mover that satisfies the given collision planes. The push of each plane is written back into the span.
    /// </summary>
    /// <param name="targetDelta">The desired movement from the position used to generate the collision planes.</param>
    /// <param name="planes">The collision planes.</param>
    /// <param name="count">The number of collision planes.</param>
    public static PlaneSolverResult SolvePlanes(Vec2 targetDelta, Span<CollisionPlane> planes, int count)
    {
        for (int i = 0; i < count; ++i)
        {
            planes[i].Push = 0.0f;
        }

        Vec2 delta = targetDelta;
        float tolerance = Constants.LinearSlop;

        int iteration;
        for (iteration = 0; iteration < 20; ++iteration)
        {
            float totalPush = 0.0f;
            for (int planeIndex = 0; planeIndex < count; ++planeIndex)
            {
                ref CollisionPlane plane = ref planes[planeIndex];

                // Add slop to prevent jitter
                float separation = PlaneSeparation(plane.Plane, delta) + Constants.LinearSlop;

                float push = -separation;

                // Clamp accumulated push
                float accumulatedPush = plane.Push;
                plane.Push = ClampFloat(plane.Push + push, 0.0f, plane.PushLimit);
                push = plane.Push - accumulatedPush;
                delta = MulAdd(delta, push, plane.Plane.Normal);

                // Track maximum push for convergence
                totalPush += AbsFloat(push);
            }

            if (totalPush < tolerance)
            {
                break;
            }
        }

        return new PlaneSolverResult { Translation = delta, IterationCount = iteration };
    }

    /// <summary>Clips the velocity against the given collision planes. Planes with zero push or no clipVelocity are ignored.</summary>
    public static Vec2 ClipVector(Vec2 vector, ReadOnlySpan<CollisionPlane> planes, int count)
    {
        Vec2 v = vector;

        for (int planeIndex = 0; planeIndex < count; ++planeIndex)
        {
            ref readonly CollisionPlane plane = ref planes[planeIndex];
            if (plane.Push == 0.0f || plane.ClipVelocity == false)
            {
                continue;
            }

            v = MulSub(v, MinFloat(0.0f, Dot(v, plane.Plane.Normal)), plane.Plane.Normal);
        }

        return v;
    }
}
