using System;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Animation.Cases;

/// <summary>
/// Inverse kinematics (ADR 0028): the three solvers over a skeleton with an arm, a tentacle and a head, checked by the constraints a solution has to satisfy, measured in double precision from the pose's own matrices
/// (a target is reached when it can be, bones keep their lengths, limits hold, a pole picks the side, a weight of zero changes nothing and a half weight is half the turn), and the same through
/// <see cref="IkConstraint"/> Components on a rotated, scaled and moved skeleton in a Game.
/// </summary>
public static class IkCases
{
    private static readonly double Reach = Tolerances.Of("ik-reach");
    private static readonly double BoneLength = Tolerances.Of("ik-bone-length");
    private static readonly double CcdReach = Tolerances.Of("ik-ccd-reach");
    private static readonly double Aim = Tolerances.Of("ik-aim");
    private static readonly double LimitSlack = Tolerances.Of("ik-limit");
    private static readonly double Blend = Tolerances.Of("ik-blend");

    private static double[] At(SkeletonPose pose, int joint) => At(pose.Model[joint].Translation);

    private static double[] At(Vector3 v) => [v.X, v.Y, v.Z];

    private static double[] Sub(double[] a, double[] b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];

    private static double[] Add(double[] a, double[] b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]];

    private static double[] Scale(double[] a, double s) => [a[0] * s, a[1] * s, a[2] * s];

    private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

    private static double Length(double[] a) => Math.Sqrt(Dot(a, a));

    private static double[] Unit(double[] a) => Scale(a, 1 / Length(a));

    private static double[] Cross(double[] a, double[] b) => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];

    private static double Distance(double[] a, double[] b) => Length(Sub(a, b));

    private static double[] RandomUnit(ref SeededRandom random)
    {
        while (true)
        {
            double[] v = [random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1, random.NextDouble() * 2 - 1];
            var length = Length(v);
            if (length is > 0.1 and < 1)
            {
                return Scale(v, 1 / length);
            }
        }
    }

    /// <summary>The angle of the rotation from <paramref name="a"/> to <paramref name="b"/>, worked out in double.</summary>
    private static double Angle(Quaternion a, Quaternion b)
    {
        double ax = a.X, ay = a.Y, az = a.Z, aw = a.W;
        double bx = b.X, by = b.Y, bz = b.Z, bw = b.W;

        // The relative rotation conj(a) * b has its angle in the ratio of its vector part to its scalar part, which stays accurate for turns near zero where an acos of the dot product does not.
        var w = aw * bw + ax * bx + ay * by + az * bz;
        var x = aw * bx - ax * bw - ay * bz + az * by;
        var y = aw * by + ax * bz - ay * bw - az * bx;
        var z = aw * bz - ax * by + ay * bx - az * bw;
        return 2 * Math.Atan2(Math.Sqrt(x * x + y * y + z * z), Math.Abs(w));
    }

    private static void AssertBones(SkeletonPose pose, (int From, int To, double Length)[] bones, string context)
    {
        foreach (var (from, to, length) in bones)
        {
            Assert.Near(length, Distance(At(pose, from), At(pose, to)), BoneLength, $"the bone from joint {from} to joint {to} keeps its length, {context}");
        }
    }

    private static readonly (int From, int To, double Length)[] ArmBones =
    [
        (IkSkeleton.Shoulder, IkSkeleton.Elbow, IkSkeleton.Upper),
        (IkSkeleton.Elbow, IkSkeleton.Wrist, IkSkeleton.Lower),
    ];

    private static (int From, int To, double Length)[] TentacleBones()
    {
        var bones = new (int, int, double)[5];
        for (var i = 0; i < bones.Length; i++)
        {
            bones[i] = (IkSkeleton.TentacleBase + i, IkSkeleton.TentacleBase + i + 1, IkSkeleton.TentacleBone);
        }

        return bones;
    }

    [Case]
    public static void A_two_bone_chain_puts_its_tip_on_any_target_it_can_reach_without_stretching()
    {
        var skeleton = IkSkeleton.Create();
        var arm = IkSkeleton.Chain(skeleton, "arm");
        var random = new SeededRandom(CaseSeed.Use());
        var pose = new SkeletonPose(skeleton);
        for (var trial = 0; trial < 300; trial++)
        {
            pose.Reset();
            var start = At(pose, IkSkeleton.Shoulder);
            var target = Add(start, Scale(RandomUnit(ref random), 0.12 + random.NextDouble() * 0.76));
            IkSolvers.Solve(pose, arm, new Vector3((float)target[0], (float)target[1], (float)target[2]), null, 1f);
            Assert.Near(0, Distance(At(pose, IkSkeleton.Wrist), target), Reach, $"the wrist reaches the target, trial {trial}");
            AssertBones(pose, ArmBones, $"trial {trial}");
            Assert.Near(0, Distance(At(pose, IkSkeleton.Shoulder), start), Reach, "the root of the chain does not move");
        }
    }

    [Case]
    public static void A_two_bone_chain_that_cannot_reach_straightens_toward_the_target_or_folds_as_far_as_it_can()
    {
        var skeleton = IkSkeleton.Create();
        var arm = IkSkeleton.Chain(skeleton, "arm");
        var random = new SeededRandom(CaseSeed.Use());
        var pose = new SkeletonPose(skeleton);
        for (var trial = 0; trial < 100; trial++)
        {
            pose.Reset();
            var start = At(pose, IkSkeleton.Shoulder);
            var direction = RandomUnit(ref random);

            // Beyond the arm's length it stretches out as far as it goes, along the line to the target.
            var far = Add(start, Scale(direction, 1.2 + random.NextDouble() * 2));
            IkSolvers.Solve(pose, arm, new Vector3((float)far[0], (float)far[1], (float)far[2]), null, 1f);
            var straight = Add(start, Scale(direction, IkSkeleton.Upper + IkSkeleton.Lower));
            Assert.Near(0, Distance(At(pose, IkSkeleton.Wrist), straight), Reach, $"the arm is straight toward the target, trial {trial}");
            Assert.Near(0, Distance(At(pose, IkSkeleton.Elbow), Add(start, Scale(direction, IkSkeleton.Upper))), Reach, "the elbow is on the line");
            AssertBones(pose, ArmBones, $"far, trial {trial}");

            // Closer than the difference of the bones, it folds back on itself and the tip is as near as the bones allow.
            pose.Reset();
            var near = Add(start, Scale(direction, 0.01 + random.NextDouble() * 0.05));
            IkSolvers.Solve(pose, arm, new Vector3((float)near[0], (float)near[1], (float)near[2]), null, 1f);
            var folded = Add(start, Scale(Unit(Sub(near, start)), IkSkeleton.Upper - IkSkeleton.Lower));
            Assert.Near(0, Distance(At(pose, IkSkeleton.Wrist), folded), Reach, $"the arm folds up toward the target, trial {trial}");
            AssertBones(pose, ArmBones, $"near, trial {trial}");
        }
    }

    [Case]
    public static void A_pole_picks_the_side_the_elbow_bends_toward_and_the_opposite_pole_mirrors_it()
    {
        var skeleton = IkSkeleton.Create();
        var arm = IkSkeleton.Chain(skeleton, "arm");
        var random = new SeededRandom(CaseSeed.Use());
        var pose = new SkeletonPose(skeleton);
        for (var trial = 0; trial < 200; trial++)
        {
            pose.Reset();
            var start = At(pose, IkSkeleton.Shoulder);
            var direction = RandomUnit(ref random);
            var target = Add(start, Scale(direction, 0.2 + random.NextDouble() * 0.6));
            var toTarget = Unit(Sub(target, start));

            // A pole that is not along the line to the target, as a point a metre or so away.
            var side = Cross(toTarget, RandomUnit(ref random));
            while (Length(side) < 0.2)
            {
                side = Cross(toTarget, RandomUnit(ref random));
            }

            side = Unit(side);
            var elbows = new double[2][];
            for (var sign = 0; sign < 2; sign++)
            {
                pose.Reset();
                var pole = Add(start, Scale(Add(Scale(toTarget, 0.3), Scale(side, sign == 0 ? 1.0 : -1.0)), 1.0));
                IkSolvers.Solve(pose, arm, new Vector3((float)target[0], (float)target[1], (float)target[2]), new Vector3((float)pole[0], (float)pole[1], (float)pole[2]), 1f);
                Assert.Near(0, Distance(At(pose, IkSkeleton.Wrist), target), Reach, $"the wrist reaches the target with a pole, trial {trial}");
                AssertBones(pose, ArmBones, $"pole, trial {trial}");

                // The elbow's offset from the line to the target points the way the pole's does.
                var elbow = Sub(At(pose, IkSkeleton.Elbow), start);
                var bend = Sub(elbow, Scale(toTarget, Dot(elbow, toTarget)));
                Assert.True(Dot(bend, side) * (sign == 0 ? 1 : -1) > 0.01, $"the elbow bends toward the pole, trial {trial}, side {sign}");
                elbows[sign] = bend;
            }

            // The two solutions are mirror images across the line to the target.
            Assert.Near(Length(elbows[0]), Length(elbows[1]), Reach, "the mirrored bends are as far from the line");
            Assert.Near(0, Length(Add(elbows[0], elbows[1])), Reach, "the bends point opposite ways");
        }
    }

    [Case]
    public static void A_weight_of_zero_changes_nothing_and_a_half_weight_turns_each_joint_half_as_far()
    {
        var skeleton = IkSkeleton.Create();
        var random = new SeededRandom(CaseSeed.Use());
        foreach (var name in new[] { "arm", "tentacle", "tentacle-limited", "gaze" })
        {
            var chain = IkSkeleton.Chain(skeleton, name);
            for (var trial = 0; trial < 40; trial++)
            {
                var full = new SkeletonPose(skeleton);
                var half = new SkeletonPose(skeleton);
                var none = new SkeletonPose(skeleton);
                var start = At(full, chain.Joints[0]);
                var target = Add(start, Scale(RandomUnit(ref random), 0.2 + random.NextDouble() * 0.6));
                var t = new Vector3((float)target[0], (float)target[1], (float)target[2]);
                var pole = new Vector3(0.3f, 2.5f, 1f);

                IkSolvers.Solve(full, chain, t, pole, 1f);
                IkSolvers.Solve(half, chain, t, pole, 0.5f);
                IkSolvers.Solve(none, chain, t, pole, 0f);
                var untouched = new SkeletonPose(skeleton);
                IkSolvers.Solve(untouched, chain, t, pole, float.NaN);
                IkSolvers.Solve(untouched, chain, t, pole, -1f);
                IkSolvers.Solve(untouched, chain, new Vector3(float.NaN, 0, 0), pole, 1f);

                var rest = new SkeletonPose(skeleton);
                for (var j = 0; j < skeleton.JointCount; j++)
                {
                    Assert.Equal(rest.LocalRotation[j], none.LocalRotation[j], $"a weight of zero leaves joint {j} alone ({name})");
                    Assert.Equal(rest.Model[j], none.Model[j], $"a weight of zero leaves the matrix of joint {j} alone ({name})");
                    Assert.Equal(rest.LocalRotation[j], untouched.LocalRotation[j], $"a weight that is not above zero or a target that is not finite leaves joint {j} alone ({name})");
                }

                foreach (var joint in chain.Joints)
                {
                    var whole = Angle(rest.LocalRotation[joint], full.LocalRotation[joint]);
                    var part = Angle(rest.LocalRotation[joint], half.LocalRotation[joint]);
                    Assert.Near(whole / 2, part, Blend, $"joint {joint} of {name} turns half as far at half weight, trial {trial}");
                }

                for (var j = 0; j < skeleton.JointCount; j++)
                {
                    if (Array.IndexOf(chain.Joints, j) < 0)
                    {
                        Assert.Equal(rest.LocalRotation[j], half.LocalRotation[j], $"joint {j} is not in {name} and is not turned");
                    }
                }
            }
        }
    }

    [Case]
    public static void A_ccd_chain_reaches_a_target_inside_its_length_and_keeps_every_bone_the_same_length()
    {
        var skeleton = IkSkeleton.Create();
        var tentacle = IkSkeleton.Chain(skeleton, "tentacle");
        var random = new SeededRandom(CaseSeed.Use());
        var pose = new SkeletonPose(skeleton);
        var bones = TentacleBones();
        for (var trial = 0; trial < 200; trial++)
        {
            pose.Reset();
            var start = At(pose, IkSkeleton.TentacleBase);
            var target = Add(start, Scale(RandomUnit(ref random), 0.3 + random.NextDouble() * 1.0));
            IkSolvers.Solve(pose, tentacle, new Vector3((float)target[0], (float)target[1], (float)target[2]), null, 1f);
            Assert.Near(0, Distance(At(pose, IkSkeleton.TentacleTip), target), CcdReach, $"the tentacle's tip reaches the target, trial {trial}");
            AssertBones(pose, bones, $"trial {trial}");
            Assert.Near(0, Distance(At(pose, IkSkeleton.TentacleBase), start), Reach, "the base of the chain does not move");
        }
    }

    [Case]
    public static void A_ccd_chain_that_cannot_reach_reaches_out_toward_the_target_as_far_as_its_length_allows()
    {
        var skeleton = IkSkeleton.Create();
        var tentacle = IkSkeleton.Chain(skeleton, "tentacle");
        var random = new SeededRandom(CaseSeed.Use());
        var pose = new SkeletonPose(skeleton);
        for (var trial = 0; trial < 60; trial++)
        {
            pose.Reset();
            var start = At(pose, IkSkeleton.TentacleBase);
            var direction = RandomUnit(ref random);
            var target = Add(start, Scale(direction, 2.5 + random.NextDouble() * 2));
            IkSolvers.Solve(pose, tentacle, new Vector3((float)target[0], (float)target[1], (float)target[2]), null, 1f);
            var straight = Add(start, Scale(direction, 5 * IkSkeleton.TentacleBone));
            Assert.Near(0, Distance(At(pose, IkSkeleton.TentacleTip), straight), CcdReach, $"the tentacle is straight toward the target, trial {trial}");
            AssertBones(pose, TentacleBones(), $"trial {trial}");
        }
    }

    [Case]
    public static void A_ccd_chain_with_limits_never_turns_a_joint_past_its_limit_from_its_rest_pose_and_gets_no_further_away()
    {
        var skeleton = IkSkeleton.Create();
        var limited = IkSkeleton.Chain(skeleton, "tentacle-limited");
        var random = new SeededRandom(CaseSeed.Use());
        var pose = new SkeletonPose(skeleton);
        var rest = new SkeletonPose(skeleton);
        var restTip = At(rest, IkSkeleton.TentacleTip);
        for (var trial = 0; trial < 200; trial++)
        {
            pose.Reset();
            var start = At(pose, IkSkeleton.TentacleBase);
            var target = Add(start, Scale(RandomUnit(ref random), 0.2 + random.NextDouble() * 1.4));
            IkSolvers.Solve(pose, limited, new Vector3((float)target[0], (float)target[1], (float)target[2]), null, 1f);
            for (var i = 0; i < limited.Joints.Length - 1; i++)
            {
                var joint = limited.Joints[i];
                var turn = Angle(rest.LocalRotation[joint], pose.LocalRotation[joint]);
                Assert.True(turn <= IkSkeleton.Limit + LimitSlack, $"joint {joint} is turned {turn} from its rest pose, past the limit {IkSkeleton.Limit}, trial {trial}");
            }

            AssertBones(pose, TentacleBones(), $"trial {trial}");
            Assert.True(Distance(At(pose, IkSkeleton.TentacleTip), target) <= Distance(restTip, target) + CcdReach, $"the limited tentacle ends no further from the target than it began, trial {trial}");
        }
    }

    [Case]
    public static void A_look_at_chain_turns_its_aim_axis_onto_the_target_and_moves_nothing_else()
    {
        var skeleton = IkSkeleton.Create();
        var gaze = IkSkeleton.Chain(skeleton, "gaze");
        var random = new SeededRandom(CaseSeed.Use());
        var pose = new SkeletonPose(skeleton);
        for (var trial = 0; trial < 300; trial++)
        {
            pose.Reset();
            var head = At(pose, IkSkeleton.Head);
            var target = Add(head, Scale(RandomUnit(ref random), 0.5 + random.NextDouble() * 4));
            IkSolvers.Solve(pose, gaze, new Vector3((float)target[0], (float)target[1], (float)target[2]), null, 1f);

            var aim = Vector3.Transform(Vector3.UnitZ, pose.ModelRotation[IkSkeleton.Head]);
            var wanted = Unit(Sub(target, head));
            var error = Length(Cross(At(aim), wanted));
            Assert.Near(0, error, Aim, $"the aim axis points at the target, trial {trial}");
            Assert.True(Dot(At(aim), wanted) > 0, $"the aim axis points toward the target and not away, trial {trial}");
            Assert.Near(0, Distance(At(pose, IkSkeleton.Head), head), Reach, "the head does not move");
        }
    }

    private static (Entity Skeleton, Entity Target, Entity Pole, SkeletalRig Rig) Armed(Vector3 rootPosition, float degrees, float scale)
    {
        var rig = new SkeletalRig(IkSkeleton.Create());
        var skeleton = rig.Spawn();
        rig.World.Get<LocalTransform>(skeleton) = new LocalTransform
        {
            Position = rootPosition,
            Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180f),
            Scale = new Vector3(scale),
        };
        var target = rig.World.Create();
        rig.World.Add(target, LocalTransform.Identity);
        var pole = rig.World.Create();
        rig.World.Add(pole, LocalTransform.Identity);
        return (skeleton, target, pole, rig);
    }

    private static Vector3 ShoulderInWorld(SkeletalRig rig, Entity skeleton) => Vector3.Transform(rig.PoseOf(skeleton).Model[IkSkeleton.Shoulder].Translation, rig.World.Get<WorldTransform>(skeleton).Matrix);

    private static Vector3 InWorld(SkeletalRig rig, Entity skeleton, int joint) => Vector3.Transform(rig.PoseOf(skeleton).Model[joint].Translation, rig.World.Get<WorldTransform>(skeleton).Matrix);

    [Case]
    public static void An_ik_constraint_on_a_moved_rotated_and_scaled_skeleton_brings_the_tip_to_the_targets_world_position()
    {
        var (skeleton, target, pole, rig) = Armed(new Vector3(2, 0.5f, -1), 40, 1.5f);
        using (rig)
        {
            rig.Step(2);
            var constraint = rig.World.Create();
            rig.World.Add(constraint, IkConstraint.Create(skeleton, "arm", target, pole));
            var shoulder = ShoulderInWorld(rig, skeleton);

            var random = new SeededRandom(CaseSeed.Use());
            for (var trial = 0; trial < 30; trial++)
            {
                // The arm's reach in the World is 0.9 times the skeleton's scale of 1.5.
                var offset = RandomUnit(ref random);
                var distance = 1.5 * (0.15 + random.NextDouble() * 0.7);
                var wanted = shoulder + new Vector3((float)(offset[0] * distance), (float)(offset[1] * distance), (float)(offset[2] * distance));
                rig.World.Get<LocalTransform>(target) = LocalTransform.FromPosition(wanted);
                rig.World.Get<LocalTransform>(pole) = LocalTransform.FromPosition(shoulder + new Vector3(0, 3, 3));
                rig.Step(2);
                var tip = InWorld(rig, skeleton, IkSkeleton.Wrist);
                Assert.Near(0, Vector3.Distance(tip, wanted), Reach * 1.5, $"the wrist is at the target in the World, trial {trial}");
            }
        }
    }

    [Case]
    public static void An_ik_constraint_with_a_pole_bends_toward_it_and_one_with_no_weight_or_no_target_or_an_unknown_chain_changes_nothing()
    {
        var (skeleton, target, pole, rig) = Armed(new Vector3(-1, 0, 2), -70, 1f);
        using (rig)
        {
            rig.Step(2);
            var shoulder = ShoulderInWorld(rig, skeleton);
            var wanted = shoulder + new Vector3(0.3f, -0.2f, 0.35f);
            rig.World.Get<LocalTransform>(target) = LocalTransform.FromPosition(wanted);

            var constraint = rig.World.Create();
            rig.World.Add(constraint, IkConstraint.Create(skeleton, "arm", target, pole));
            var line = Vector3.Normalize(wanted - shoulder);
            var bends = new Vector3[2];
            for (var side = 0; side < 2; side++)
            {
                var direction = side == 0 ? new Vector3(0, 1, 0) : new Vector3(0, -1, 0);
                rig.World.Get<LocalTransform>(pole) = LocalTransform.FromPosition(shoulder + direction * 2);
                rig.Step(2);
                var elbow = InWorld(rig, skeleton, IkSkeleton.Elbow) - shoulder;
                bends[side] = elbow - line * Vector3.Dot(elbow, line);
                Assert.True(Vector3.Dot(bends[side], direction) > 0.05f, $"the elbow bends toward the pole, side {side}");
            }

            Assert.True(Vector3.Dot(bends[0], bends[1]) < 0, "the two poles bend the elbow opposite ways");

            var rest = new SkeletonPose(IkSkeleton.Create());
            rig.World.Get<IkConstraint>(constraint).Weight = 0;
            rig.Step(2);
            for (var j = 0; j < rest.Model.Length; j++)
            {
                Assert.Equal(rest.Model[j], rig.PoseOf(skeleton).Model[j], $"a constraint with no weight leaves joint {j} at rest");
            }

            rig.World.Get<IkConstraint>(constraint) = IkConstraint.Create(skeleton, "no-such-chain", target, pole);
            rig.Step(2);
            Assert.Equal(rest.Model[IkSkeleton.Wrist], rig.PoseOf(skeleton).Model[IkSkeleton.Wrist], "a constraint on a chain the skeleton lacks is ignored");

            rig.World.Get<IkConstraint>(constraint) = IkConstraint.Create(skeleton, "arm", target, pole);
            rig.World.Destroy(target);
            rig.Step(2);
            Assert.Equal(rest.Model[IkSkeleton.Wrist], rig.PoseOf(skeleton).Model[IkSkeleton.Wrist], "a constraint whose target is destroyed is ignored");
        }
    }
}
