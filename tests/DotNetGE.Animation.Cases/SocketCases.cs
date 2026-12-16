using System;
using System.Numerics;
using DotNetGE.Ecs;
using DotNetGE.Graphics;
using DotNetGE.Testing.Cases;
using DotNetGE.Transforms;

namespace DotNetGE.Animation.Cases;

/// <summary>
/// Sockets and the Skin Palette (ADR 0028, ADR 0011): an Entity with a <see cref="Socket"/> takes its world Transform from a joint of its parent's pose, and the Entities below it follow in the same Frame, checked at
/// every Frame against the matrices of the naive pose model; and the palette a Renderer reads is the pose's skin matrices and morph weights, dropped when the skeleton goes.
/// </summary>
public static class SocketCases
{
    private static readonly double Tolerance = Tolerances.Of("pose-matrix");

    private static double[] Offset(Vector3 position, Quaternion rotation) => PoseReference.Compose([position.X, position.Y, position.Z], [rotation.X, rotation.Y, rotation.Z, rotation.W], [1, 1, 1]);

    private static void AssertMatrix(double[] expected, Matrix4x4 actual, string what)
    {
        var got = PoseReference.ToDouble(actual);
        for (var i = 0; i < 16; i++)
        {
            Assert.Near(expected[i], got[i], Tolerance, $"{what}, element {i}");
        }
    }

    [Case]
    public static void A_socketed_entity_and_the_entities_below_it_follow_the_joint_at_every_frame_as_the_reference_has_it()
    {
        var skeleton = SampleSkeleton.Create();
        var random = new SeededRandom(CaseSeed.Use());
        var clip = SampleClip.Random(ref random, skeleton, loops: true);
        using var rig = new SkeletalRig(skeleton, ("walk", clip));
        var root = rig.Spawn("walk");

        var socket = rig.World.Create();
        var position = new Vector3(0.1f, 0.2f, -0.05f);
        var rotation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Normalize(new Vector3(1, 2, 3)), 0.8f));
        rig.World.Add(socket, new ParentLink { Value = root });
        rig.World.Add(socket, new Socket { Joint = SampleSkeleton.HandLeft, Position = position, Rotation = rotation });

        var held = rig.World.Create();
        var heldLocal = new LocalTransform { Position = new Vector3(0, 0.5f, 0.1f), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.4f), Scale = Vector3.One };
        rig.World.Add(held, heldLocal);
        rig.World.Add(held, new ParentLink { Value = socket });

        var tip = rig.World.Create();
        var tipLocal = LocalTransform.FromPosition(new Vector3(0, 0, 0.3f));
        rig.World.Add(tip, tipLocal);
        rig.World.Add(tip, new ParentLink { Value = held });

        var offset = Offset(position, rotation);
        var heldMatrix = PoseReference.Compose([0, 0.5, 0.1], [heldLocal.Rotation.X, heldLocal.Rotation.Y, heldLocal.Rotation.Z, heldLocal.Rotation.W], [1, 1, 1]);
        var tipMatrix = PoseReference.Compose([0, 0, 0.3], [0, 0, 0, 1], [1, 1, 1]);
        for (var frame = 1; frame <= 60; frame++)
        {
            // The skeleton's own Transform moves every Frame, so the Socket has to carry the Frame's own world Transform and not last Frame's.
            rig.World.Get<LocalTransform>(root) = new LocalTransform
            {
                Position = new Vector3(frame * 0.05f, 0, -frame * 0.02f),
                Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, frame * 0.03f),
                Scale = Vector3.One,
            };
            rig.Step();
            var time = (frame - 1) / 64.0;
            var (model, _, _) = PoseReference.Evaluate(skeleton, [new ReferenceLayer(clip, time, 1, -1, false)]);
            var rootWorld = PoseReference.ToDouble(rig.World.Get<WorldTransform>(root).Matrix);

            var socketWorld = PoseReference.Multiply(PoseReference.Multiply(offset, model[SampleSkeleton.HandLeft]), rootWorld);
            AssertMatrix(socketWorld, rig.World.Get<WorldTransform>(socket).Matrix, $"the socket's world Transform, frame {frame}");

            var heldWorld = PoseReference.Multiply(heldMatrix, socketWorld);
            AssertMatrix(heldWorld, rig.World.Get<WorldTransform>(held).Matrix, $"the held entity's world Transform, frame {frame}");
            AssertMatrix(PoseReference.Multiply(tipMatrix, heldWorld), rig.World.Get<WorldTransform>(tip).Matrix, $"the entity two levels below the socket, frame {frame}");
        }
    }

    [Case]
    public static void A_socket_needs_no_world_transform_of_its_own_and_one_whose_parent_has_no_pose_stays_where_it_is()
    {
        var skeleton = SampleSkeleton.Create();
        using var rig = new SkeletalRig(skeleton);
        var root = rig.Spawn();
        var socket = rig.World.Create();
        rig.World.Add(socket, new ParentLink { Value = root });
        rig.World.Add(socket, Socket.Create(SampleSkeleton.Head));

        var stray = rig.World.Create();
        var plain = rig.World.Create();
        rig.World.Add(stray, new ParentLink { Value = plain });
        rig.World.Add(stray, Socket.Create(0));

        var outOfRange = rig.World.Create();
        rig.World.Add(outOfRange, new ParentLink { Value = root });
        rig.World.Add(outOfRange, Socket.Create(99));

        rig.Step(3);
        Assert.True(rig.World.Has<WorldTransform>(socket), "the socket was given a world Transform");
        var rest = new SkeletonPose(skeleton.Skeleton);
        AssertMatrix(PoseReference.ToDouble(rest.Model[SampleSkeleton.Head]), rig.World.Get<WorldTransform>(socket).Matrix, "a socket on the head of a skeleton at rest and at the origin sits at the head's rest matrix");
        Assert.Equal(Matrix4x4.Identity, rig.World.Get<WorldTransform>(stray).Matrix, "a socket whose parent has no pose is left alone");
        Assert.Equal(Matrix4x4.Identity, rig.World.Get<WorldTransform>(outOfRange).Matrix, "a socket on a joint the skeleton does not have is left alone");
    }

    [Case]
    public static void The_skin_palette_is_the_poses_skin_matrices_and_morph_weights_and_goes_with_the_skeleton()
    {
        var skeleton = SampleSkeleton.Create();
        var random = new SeededRandom(CaseSeed.Use());
        var clip = SampleClip.Random(ref random, skeleton, loops: true);
        using var rig = new SkeletalRig(skeleton, ("walk", clip));
        var root = rig.Spawn("walk");
        var palettes = SkinPalettes.Of(rig.World);
        Assert.Equal(0, palettes.Count);

        for (var frame = 1; frame <= 20; frame++)
        {
            rig.Step();
            Assert.True(palettes.TryGet(root, out var palette), "the skeleton has a palette");
            var (_, skin, morph) = PoseReference.Evaluate(skeleton, [new ReferenceLayer(clip, (frame - 1) / 64.0, 1, -1, false)]);
            Assert.Equal(skeleton.Count, palette.Joints.Length);
            for (var j = 0; j < palette.Joints.Length; j++)
            {
                AssertMatrix(skin[j], palette.Joints[j], $"the palette's matrix of joint {j}, frame {frame}");
            }

            for (var m = 0; m < morph.Length; m++)
            {
                Assert.Near(morph[m], palette.Morph[m], Tolerances.Of("pose-morph"), $"the palette's morph weight {m}, frame {frame}");
            }
        }

        Assert.Equal(1, palettes.Count);
        rig.World.Destroy(root);
        rig.Step();
        Assert.Equal(0, palettes.Count);
        Assert.False(palettes.TryGet(root, out _), "a destroyed skeleton's palette is dropped");
    }
}
