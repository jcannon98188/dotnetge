using System;
using System.Numerics;

namespace DotNetGE.Animation;

/// <summary>
/// The inverse-kinematics solvers of ADR 0028, each working on a <see cref="SkeletonPose"/> in the skeleton's model space: a two-bone analytic solver with an optional pole, cyclic coordinate descent with a limit
/// on each joint's turn from its rest rotation, and look-at. Each takes a blend weight: 0 leaves the pose exactly as it was, 1 applies the full solution, and between them each chain joint's rotation is a spherical
/// blend of the two. Solvers only rotate joints (bone lengths never change) and leave the pose's matrices up to date. Targets and poles are positions in model space.
/// </summary>
[UnstableApi]
public static class IkSolvers
{
    /// <summary>How close CCD gets the tip to the target before it stops iterating, in model-space units.</summary>
    public const float CcdTolerance = 1e-4f;

    /// <summary>The most sweeps over the chain CCD makes.</summary>
    public const int MaxCcdSweeps = 128;

    private const float Epsilon = 1e-6f;

    /// <summary>Solves <paramref name="chain"/> with the solver it names.</summary>
    /// <param name="pose">The pose, with up-to-date matrices; its matrices are up to date again afterwards.</param>
    /// <param name="chain">A chain of the pose's skeleton.</param>
    /// <param name="target">Where the tip should go (the aim point for look-at), in model space.</param>
    /// <param name="pole">For a two-bone chain, the point the middle joint bends toward, in model space; null keeps the bend the pose has.</param>
    /// <param name="weight">How much of the solution to apply, clamped to 0 to 1.</param>
    public static void Solve(SkeletonPose pose, IkChain chain, Vector3 target, Vector3? pole, float weight)
    {
        ArgumentNullException.ThrowIfNull(pose);
        ArgumentNullException.ThrowIfNull(chain);
        if (!(weight > 0) || !IsFinite(target) || (pole is { } p && !IsFinite(p)))
        {
            return;
        }

        weight = Math.Min(weight, 1f);
        var originals = new Quaternion[chain.Joints.Length];
        for (var i = 0; i < originals.Length; i++)
        {
            originals[i] = pose.LocalRotation[chain.Joints[i]];
        }

        switch (chain.Solver)
        {
            case IkSolverKind.TwoBone:
                SolveTwoBone(pose, chain, target, pole);
                break;
            case IkSolverKind.Ccd:
                SolveCcd(pose, chain, target);
                break;
            case IkSolverKind.LookAt:
                SolveLookAt(pose, chain, target);
                break;
        }

        if (weight < 1f)
        {
            for (var i = 0; i < originals.Length; i++)
            {
                var joint = chain.Joints[i];
                pose.LocalRotation[joint] = Quaternion.Normalize(Quaternion.Slerp(originals[i], pose.LocalRotation[joint], weight));
            }

            pose.ForwardKinematics();
        }
    }

    private static bool IsFinite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    private static void SolveTwoBone(SkeletonPose pose, IkChain chain, Vector3 target, Vector3? pole)
    {
        int a = chain.Joints[0], b = chain.Joints[1], c = chain.Joints[2];
        var start = pose.Model[a].Translation;
        var middle = pose.Model[b].Translation;
        var tip = pose.Model[c].Translation;
        var upper = Vector3.Distance(start, middle);
        var lower = Vector3.Distance(middle, tip);
        var toTarget = target - start;
        var distance = toTarget.Length();
        if (upper < Epsilon || lower < Epsilon || distance < Epsilon)
        {
            return;
        }

        var direction = toTarget / distance;

        // The tip can be anywhere from |upper - lower| to upper + lower from the start.
        var reach = Math.Clamp(distance, MathF.Abs(upper - lower), upper + lower);

        // Which way the middle joint bends: toward the pole when there is one, else the way it bends now.
        var bendSource = pole is { } p ? p - start : middle - start;
        var bend = bendSource - direction * Vector3.Dot(bendSource, direction);
        if (bend.LengthSquared() < Epsilon * Epsilon)
        {
            bend = middle - start - direction * Vector3.Dot(middle - start, direction);
        }

        if (bend.LengthSquared() < Epsilon * Epsilon)
        {
            bend = Vector3.Cross(direction, MathF.Abs(direction.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        }

        bend = Vector3.Normalize(bend);

        var along = (upper * upper - lower * lower + reach * reach) / (2f * reach);
        var height = MathF.Sqrt(MathF.Max(0f, upper * upper - along * along));
        var newMiddle = start + direction * along + bend * height;
        var newTip = start + direction * reach;

        RotateInModelSpace(pose, a, ShortestArc(Vector3.Normalize(middle - start), Vector3.Normalize(newMiddle - start)));
        var movedMiddle = pose.Model[b].Translation;
        var movedTip = pose.Model[c].Translation;
        RotateInModelSpace(pose, b, ShortestArc(Vector3.Normalize(movedTip - movedMiddle), Vector3.Normalize(newTip - movedMiddle)));
    }

    private static void SolveCcd(SkeletonPose pose, IkChain chain, Vector3 target)
    {
        var joints = chain.Joints;
        var tip = joints[^1];
        var rest = pose.Skeleton.Joints;
        for (var iteration = 0; iteration < MaxCcdSweeps; iteration++)
        {
            if (Vector3.Distance(pose.Model[tip].Translation, target) < CcdTolerance)
            {
                return;
            }

            for (var i = joints.Length - 2; i >= 0; i--)
            {
                var joint = joints[i];
                var pivot = pose.Model[joint].Translation;
                var toTip = pose.Model[tip].Translation - pivot;
                var toTarget = target - pivot;
                if (toTip.LengthSquared() > Epsilon * Epsilon && toTarget.LengthSquared() > Epsilon * Epsilon)
                {
                    RotateInModelSpace(pose, joint, ShortestArc(Vector3.Normalize(toTip), Vector3.Normalize(toTarget)));
                }

                if (chain.Limits.Length != 0)
                {
                    var limit = chain.Limits[i];
                    var current = pose.LocalRotation[joint];
                    var turn = AngleBetween(rest[joint].Rotation, current);
                    if (turn > limit)
                    {
                        pose.LocalRotation[joint] = Quaternion.Normalize(Quaternion.Slerp(rest[joint].Rotation, current, limit / turn));
                        pose.ForwardKinematics();
                    }
                }
            }
        }
    }

    private static void SolveLookAt(SkeletonPose pose, IkChain chain, Vector3 target)
    {
        var joint = chain.Joints[0];
        var toTarget = target - pose.Model[joint].Translation;
        if (toTarget.LengthSquared() < Epsilon * Epsilon)
        {
            return;
        }

        var current = Vector3.Transform(chain.AimAxis, pose.ModelRotation[joint]);
        RotateInModelSpace(pose, joint, ShortestArc(Vector3.Normalize(current), Vector3.Normalize(toTarget)));
    }

    /// <summary>The angle, in radians, of the rotation that takes <paramref name="a"/> to <paramref name="b"/>.</summary>
    public static float AngleBetween(Quaternion a, Quaternion b)
    {
        // The relative rotation's vector part against its scalar part keeps small angles accurate, which an acos of the dot product does not.
        var relative = Quaternion.Concatenate(Quaternion.Inverse(Quaternion.Normalize(a)), Quaternion.Normalize(b));
        return 2f * MathF.Atan2(new Vector3(relative.X, relative.Y, relative.Z).Length(), MathF.Abs(relative.W));
    }

    /// <summary>The rotation of the shortest arc that takes the unit vector <paramref name="from"/> to the unit vector <paramref name="to"/>.</summary>
    public static Quaternion ShortestArc(Vector3 from, Vector3 to)
    {
        var dot = Vector3.Dot(from, to);
        var cross = Vector3.Cross(from, to);

        // Only vectors that are the same or exactly opposite to within float rounding are special: a small turn is still a turn, and a CCD sweep needs the ones of a thousandth of a radian.
        if (cross.LengthSquared() < 1e-14f)
        {
            if (dot > 0)
            {
                return Quaternion.Identity;
            }

            var axis = Vector3.Cross(from, MathF.Abs(from.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }

        return Quaternion.Normalize(new Quaternion(cross, 1f + dot));
    }

    /// <summary>Turns a joint (and so everything below it) by a rotation given in model space, then rebuilds the pose's matrices.</summary>
    private static void RotateInModelSpace(SkeletonPose pose, int joint, Quaternion delta)
    {
        if (delta == Quaternion.Identity)
        {
            return;
        }

        var model = Quaternion.Concatenate(pose.ModelRotation[joint], delta);
        var parent = pose.Skeleton.Joints[joint].Parent;
        var parentRotation = parent < 0 ? Quaternion.Identity : pose.ModelRotation[parent];
        pose.LocalRotation[joint] = Quaternion.Normalize(Quaternion.Concatenate(model, Quaternion.Inverse(parentRotation)));
        pose.ForwardKinematics();
    }
}
