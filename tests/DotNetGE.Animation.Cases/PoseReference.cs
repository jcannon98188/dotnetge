using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Sampling;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Animation.Cases;

/// <summary>The sample skeleton of the skeletal Cases (ADR 0028): a small humanoid of eight joints with rotated, scaled rest poses, and the plain numbers a reference model reads.</summary>
internal sealed class SampleSkeleton
{
    public const int Root = 0;
    public const int Spine = 1;
    public const int Neck = 2;
    public const int Head = 3;
    public const int ShoulderLeft = 4;
    public const int ElbowLeft = 5;
    public const int HandLeft = 6;
    public const int ShoulderRight = 7;

    public static readonly string[] MorphNames = ["smile", "blink"];

    private static readonly (string Name, int Parent, Vector3 Position, Vector3 Axis, float Degrees, Vector3 Scale)[] Rest =
    [
        ("root", -1, new Vector3(0, 0, 0), Vector3.UnitY, 0, Vector3.One),
        ("spine", 0, new Vector3(0, 1, 0), Vector3.UnitX, 8, new Vector3(1.1f, 1, 1.1f)),
        ("neck", 1, new Vector3(0, 0.8f, 0), Vector3.UnitX, -12, Vector3.One),
        ("head", 2, new Vector3(0, 0.3f, 0.05f), Vector3.UnitY, 25, new Vector3(0.9f, 0.9f, 0.9f)),
        ("shoulder.L", 1, new Vector3(0.3f, 0.6f, 0), Vector3.UnitZ, 20, Vector3.One),
        ("elbow.L", 4, new Vector3(0.4f, 0, 0), Vector3.UnitZ, -35, new Vector3(1, 1.2f, 1)),
        ("hand.L", 5, new Vector3(0.35f, 0, 0), Vector3.UnitX, 40, Vector3.One),
        ("shoulder.R", 1, new Vector3(-0.3f, 0.6f, 0), Vector3.UnitZ, -20, Vector3.One),
    ];

    private SampleSkeleton(Skeleton skeleton, int[] parent, double[][] position, double[][] rotation, double[][] scale)
    {
        Skeleton = skeleton;
        Parent = parent;
        RestPosition = position;
        RestRotation = rotation;
        RestScale = scale;
    }

    public Skeleton Skeleton { get; }

    public int[] Parent { get; }

    public double[][] RestPosition { get; }

    public double[][] RestRotation { get; }

    public double[][] RestScale { get; }

    public int Count => Parent.Length;

    public static SampleSkeleton Create()
    {
        var models = new Matrix4x4[Rest.Length];
        var joints = new JointDefinition[Rest.Length];
        var parent = new int[Rest.Length];
        var position = new double[Rest.Length][];
        var rotation = new double[Rest.Length][];
        var scale = new double[Rest.Length][];
        for (var i = 0; i < Rest.Length; i++)
        {
            var r = Rest[i];
            var q = Quaternion.CreateFromAxisAngle(Vector3.Normalize(r.Axis), r.Degrees * MathF.PI / 180f);
            var local = Matrix4x4.CreateScale(r.Scale) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(r.Position);
            models[i] = r.Parent < 0 ? local : local * models[r.Parent];
            Matrix4x4.Invert(models[i], out var inverseBind);
            joints[i] = new JointDefinition(r.Name, r.Parent, r.Position, q, r.Scale, inverseBind);
            parent[i] = r.Parent;
            position[i] = [r.Position.X, r.Position.Y, r.Position.Z];
            rotation[i] = [q.X, q.Y, q.Z, q.W];
            scale[i] = [r.Scale.X, r.Scale.Y, r.Scale.Z];
        }

        return new SampleSkeleton(new Skeleton(joints, MorphNames), parent, position, rotation, scale);
    }

    public string NameOf(int joint) => Rest[joint].Name;
}

/// <summary>A clip as a Case drew it: the keys of each joint's tracks (by joint index) and of each morph target, as plain data a reference model reads next to the engine's built clip.</summary>
internal sealed class SampleClip
{
    public required TrackData?[] Position { get; init; }

    public required TrackData?[] Rotation { get; init; }

    public required TrackData?[] Scale { get; init; }

    public required TrackData?[] Morph { get; init; }

    public bool Loops { get; init; } = true;

    /// <summary>The time of the last key of any track, or 0.</summary>
    public double Duration
    {
        get
        {
            var duration = 0f;
            foreach (var group in new[] { Position, Rotation, Scale, Morph })
            {
                foreach (var track in group)
                {
                    if (track is not null)
                    {
                        duration = MathF.Max(duration, track.Times[^1]);
                    }
                }
            }

            return duration;
        }
    }

    public AnimationClip Build(SampleSkeleton skeleton)
    {
        var joints = new List<JointTrack>();
        for (var j = 0; j < skeleton.Count; j++)
        {
            if (Position[j] is null && Rotation[j] is null && Scale[j] is null)
            {
                continue;
            }

            joints.Add(JointTrack.Named(skeleton.NameOf(j), Position[j]?.Build(), Rotation[j]?.Build(), Scale[j]?.Build()));
        }

        var morphs = new List<MorphTrack>();
        for (var m = 0; m < Morph.Length; m++)
        {
            if (Morph[m] is { } track)
            {
                morphs.Add(MorphTrack.Named(SampleSkeleton.MorphNames[m], track.Build()));
            }
        }

        return new AnimationClip(joints, morphs, Loops);
    }

    /// <summary>A track that holds one value for the whole clip.</summary>
    public static TrackData Constant(params float[] value) => new()
    {
        Times = [0f],
        Values = value,
        Components = value.Length,
        Interpolation = Interpolation.Step,
        IsRotation = value.Length == 4,
    };

    public static TrackData?[] NoTracks(int count) => new TrackData?[count];

    private static TrackData RandomTrack(ref SeededRandom random, int components, bool isRotation, Interpolation interpolation)
    {
        var count = 1 + random.NextInt(5);
        var times = new float[count];
        var clock = 0f;
        for (var i = 0; i < count; i++)
        {
            times[i] = clock;
            clock += Draw.BetweenF(ref random, 0.1, 0.6);
        }

        var groups = interpolation == Interpolation.CubicSpline ? 3 : 1;
        var values = new float[count * groups * components];
        for (var key = 0; key < count; key++)
        {
            for (var group = 0; group < groups; group++)
            {
                var isValue = groups == 1 || group == 1;
                var offset = (key * groups + group) * components;
                if (isRotation && isValue)
                {
                    var q = new Quaternion(
                        Draw.BetweenF(ref random, -1, 1),
                        Draw.BetweenF(ref random, -1, 1),
                        Draw.BetweenF(ref random, -1, 1),
                        Draw.BetweenF(ref random, 0.2, 1));
                    q = Quaternion.Normalize(q);
                    values[offset] = q.X;
                    values[offset + 1] = q.Y;
                    values[offset + 2] = q.Z;
                    values[offset + 3] = q.W;
                }
                else
                {
                    for (var j = 0; j < components; j++)
                    {
                        // Positions are offsets of up to 1.5 metres; a scale stays between 0.6 and 1.4 so no joint collapses; tangents are any small vector.
                        values[offset + j] = !isValue ? Draw.BetweenF(ref random, -1, 1) : components == 3 && !isRotation ? Draw.BetweenF(ref random, -1.5, 1.5) : Draw.BetweenF(ref random, 0, 1);
                    }
                }
            }
        }

        return new TrackData { Times = times, Values = values, Components = components, Interpolation = interpolation, IsRotation = isRotation };
    }

    private static Interpolation Pick(ref SeededRandom random) => random.NextInt(3) switch
    {
        0 => Interpolation.Step,
        1 => Interpolation.Linear,
        _ => Interpolation.CubicSpline,
    };

    /// <summary>A clip with tracks on a random subset of the joints, and on some morph targets.</summary>
    public static SampleClip Random(ref SeededRandom random, SampleSkeleton skeleton, bool loops)
    {
        var count = skeleton.Count;
        var position = NoTracks(count);
        var rotation = NoTracks(count);
        var scale = NoTracks(count);
        for (var j = 0; j < count; j++)
        {
            if (Draw.Chance(ref random, 0.4))
            {
                position[j] = RandomTrack(ref random, 3, false, Pick(ref random));
            }

            if (Draw.Chance(ref random, 0.6))
            {
                rotation[j] = RandomTrack(ref random, 4, true, Pick(ref random));
            }

            if (Draw.Chance(ref random, 0.3))
            {
                var track = RandomTrack(ref random, 3, false, Interpolation.Linear);
                for (var v = 0; v < track.Values.Length; v++)
                {
                    track.Values[v] = 0.6f + 0.8f * track.Values[v];
                }

                scale[j] = track;
            }
        }

        var morph = NoTracks(SampleSkeleton.MorphNames.Length);
        for (var m = 0; m < morph.Length; m++)
        {
            if (Draw.Chance(ref random, 0.6))
            {
                morph[m] = RandomTrack(ref random, 1, false, Pick(ref random));
            }
        }

        return new SampleClip { Position = position, Rotation = rotation, Scale = scale, Morph = morph, Loops = loops };
    }
}

/// <summary>A layer of the reference pose: what the engine's <c>PoseLayer</c> says, over the plain clip data.</summary>
internal readonly record struct ReferenceLayer(SampleClip Clip, double Time, double Weight, int MaskRoot, bool Additive);

/// <summary>
/// The naive pose model (ADR 0020): written joint by joint in double precision, straight from the blending rules of ADR 0028 as the Animation package documents them, with its own quaternion and matrix code (no
/// <c>System.Numerics</c>). Normal layers blend by normalised weight, a total weight below 1 leaves the rest of the pose to the rest pose, additive layers add their offset from the rest pose, and a mask limits a layer
/// to a joint and its descendants.
/// </summary>
internal static class PoseReference
{
    public static double Wrap(SampleClip clip, double time)
    {
        var duration = clip.Duration;
        if (!(time > 0) || !(duration > 0))
        {
            return 0;
        }

        return clip.Loops ? time - Math.Floor(time / duration) * duration : Math.Min(time, duration);
    }

    private static double[] Then(double[] first, double[] second) => Reference.Multiply(second, first);

    private static double[] Inverse(double[] q) => [-q[0], -q[1], -q[2], q[3]];

    private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2] + a[3] * b[3];

    public static double[] Compose(double[] p, double[] q, double[] s)
    {
        double x = q[0], y = q[1], z = q[2], w = q[3];
        double[] m =
        [
            1 - 2 * (y * y + z * z), 2 * (x * y + w * z), 2 * (x * z - w * y), 0,
            2 * (x * y - w * z), 1 - 2 * (x * x + z * z), 2 * (y * z + w * x), 0,
            2 * (x * z + w * y), 2 * (y * z - w * x), 1 - 2 * (x * x + y * y), 0,
            p[0], p[1], p[2], 1,
        ];
        for (var row = 0; row < 3; row++)
        {
            for (var column = 0; column < 4; column++)
            {
                m[row * 4 + column] *= s[row];
            }
        }

        return m;
    }

    public static double[] Multiply(double[] a, double[] b)
    {
        var c = new double[16];
        for (var i = 0; i < 4; i++)
        {
            for (var j = 0; j < 4; j++)
            {
                var sum = 0.0;
                for (var k = 0; k < 4; k++)
                {
                    sum += a[i * 4 + k] * b[k * 4 + j];
                }

                c[i * 4 + j] = sum;
            }
        }

        return c;
    }

    public static double[] ToDouble(Matrix4x4 m) =>
    [
        m.M11, m.M12, m.M13, m.M14,
        m.M21, m.M22, m.M23, m.M24,
        m.M31, m.M32, m.M33, m.M34,
        m.M41, m.M42, m.M43, m.M44,
    ];

    private static bool Affects(SampleSkeleton skeleton, int mask, int joint)
    {
        for (var at = joint; at >= 0; at = skeleton.Parent[at])
        {
            if (mask < 0 || at == mask)
            {
                return true;
            }
        }

        return false;
    }

    private static (double[] Position, double[] Rotation, double[] Scale) SampleJoint(SampleSkeleton skeleton, SampleClip clip, int joint, double time)
    {
        var at = (float)time;
        var position = clip.Position[joint] is { } p ? Reference.Sample(p, at) : skeleton.RestPosition[joint];
        var rotation = clip.Rotation[joint] is { } r ? Reference.Sample(r, at) : skeleton.RestRotation[joint];
        var scale = clip.Scale[joint] is { } s ? Reference.Sample(s, at) : skeleton.RestScale[joint];
        return (position, rotation, scale);
    }

    /// <summary>Returns the model matrices, the skin matrices (inverse bind times model) and the morph weights.</summary>
    public static (double[][] Model, double[][] Skin, double[] Morph) Evaluate(SampleSkeleton skeleton, IReadOnlyList<ReferenceLayer> layers)
    {
        var count = skeleton.Count;
        var model = new double[count][];
        var skin = new double[count][];
        for (var j = 0; j < count; j++)
        {
            var rest = (Position: skeleton.RestPosition[j], Rotation: skeleton.RestRotation[j], Scale: skeleton.RestScale[j]);
            double total = 0;
            var sumPosition = new double[3];
            var sumScale = new double[3];
            var sumRotation = new double[4];
            double[]? first = null;
            foreach (var layer in layers)
            {
                if (layer.Additive || !(layer.Weight > 0) || !Affects(skeleton, layer.MaskRoot, j))
                {
                    continue;
                }

                var (p, q, s) = SampleJoint(skeleton, layer.Clip, j, PoseReference.Wrap(layer.Clip, layer.Time));
                total += layer.Weight;
                var sign = first is null || Dot(first, q) >= 0 ? 1 : -1;
                first ??= q;
                for (var i = 0; i < 3; i++)
                {
                    sumPosition[i] += layer.Weight * p[i];
                    sumScale[i] += layer.Weight * s[i];
                }

                for (var i = 0; i < 4; i++)
                {
                    sumRotation[i] += layer.Weight * sign * q[i];
                }
            }

            var position = (double[])rest.Position.Clone();
            var scale = (double[])rest.Scale.Clone();
            var rotation = (double[])rest.Rotation.Clone();
            if (total > 0)
            {
                var f = Math.Min(1, total);
                var blendedRotation = Reference.Normalize(sumRotation);
                var side = Dot(rest.Rotation, blendedRotation) < 0 ? -1 : 1;
                var mixed = new double[4];
                for (var i = 0; i < 4; i++)
                {
                    mixed[i] = (1 - f) * rest.Rotation[i] + f * side * blendedRotation[i];
                }

                rotation = Reference.Normalize(mixed);
                for (var i = 0; i < 3; i++)
                {
                    position[i] = rest.Position[i] + (sumPosition[i] / total - rest.Position[i]) * f;
                    scale[i] = rest.Scale[i] + (sumScale[i] / total - rest.Scale[i]) * f;
                }
            }

            foreach (var layer in layers)
            {
                if (!layer.Additive || !(layer.Weight > 0) || !Affects(skeleton, layer.MaskRoot, j))
                {
                    continue;
                }

                var (p, q, s) = SampleJoint(skeleton, layer.Clip, j, PoseReference.Wrap(layer.Clip, layer.Time));
                for (var i = 0; i < 3; i++)
                {
                    position[i] += layer.Weight * (p[i] - rest.Position[i]);
                    scale[i] += layer.Weight * (s[i] - rest.Scale[i]);
                }

                var delta = Then(Inverse(rest.Rotation), q);
                rotation = Then(rotation, Reference.Slerp([0, 0, 0, 1], delta, layer.Weight));
            }

            var local = Compose(position, rotation, scale);
            model[j] = skeleton.Parent[j] < 0 ? local : Multiply(local, model[skeleton.Parent[j]]);
            skin[j] = Multiply(ToDouble(skeleton.Skeleton.Joints[j].InverseBind), model[j]);
        }

        var morph = new double[SampleSkeleton.MorphNames.Length];
        for (var k = 0; k < morph.Length; k++)
        {
            double total = 0;
            double sum = 0;
            foreach (var layer in layers)
            {
                if (layer.Additive || !(layer.Weight > 0) || layer.Clip.Morph[k] is not { } track)
                {
                    continue;
                }

                total += layer.Weight;
                sum += layer.Weight * Reference.Sample(track, (float)PoseReference.Wrap(layer.Clip, layer.Time))[0];
            }

            morph[k] = total > 0 ? sum / total * Math.Min(1, total) : 0;
            foreach (var layer in layers)
            {
                if (layer.Additive && layer.Weight > 0 && layer.Clip.Morph[k] is { } track)
                {
                    morph[k] += layer.Weight * Reference.Sample(track, (float)PoseReference.Wrap(layer.Clip, layer.Time))[0];
                }
            }
        }

        return (model, skin, morph);
    }
}
