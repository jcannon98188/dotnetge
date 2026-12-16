using System;
using System.Numerics;

namespace DotNetGE.Animation;

/// <summary>One layer of a pose (ADR 0028): a clip at a time with a weight, optionally limited to a joint and its descendants, and optionally additive. An Animator's slots become layers.</summary>
/// <param name="Clip">The clip to sample.</param>
/// <param name="Time">Seconds of playback; the clip wraps or holds it (see <see cref="AnimationClip.Wrap"/>).</param>
/// <param name="Weight">How much the layer counts. Zero, negative and not-a-number layers are ignored.</param>
/// <param name="MaskRoot">The joint whose subtree the layer affects, or -1 for every joint.</param>
/// <param name="Additive">True when the layer adds its clip's offset from the rest pose instead of blending toward it.</param>
[UnstableApi]
public readonly record struct PoseLayer(AnimationClip Clip, double Time, float Weight, int MaskRoot = -1, bool Additive = false);

/// <summary>
/// The Pose of one skeleton (ADR 0028): the local rotation, translation and scale of every joint, the joint matrices in the skeleton's model space, the skin matrices (inverse bind times model, the Skin Palette)
/// and the morph weights, all derived and rebuilt from layers whenever <see cref="Evaluate"/> runs. Matrices follow the engine's row-vector convention, so a joint's matrix is its local matrix (scale, rotation,
/// translation) multiplied by its parent's.
/// </summary>
/// <remarks>
/// Normal layers blend by normalised weight, joint by joint: the layers that affect a joint are averaged (rotations by normalised linear blend on the shortest arc), and when their weights add up to less than one
/// the rest of the pose is the skeleton's rest pose. Additive layers then add their clip's offset from the rest pose, scaled by their weight. A layer whose clip lacks a track for a joint counts as the rest value
/// there; a morph target without a track in a layer is not counted by that layer.
/// </remarks>
[UnstableApi]
public sealed class SkeletonPose
{
    private readonly int[] _trackOf;
    private readonly bool[] _affected;
    private readonly float[] _total;
    private readonly Vector3[] _sumPosition;
    private readonly Vector3[] _sumScale;
    private readonly Vector4[] _sumRotation;
    private readonly Quaternion[] _first;
    private readonly bool[] _hasFirst;
    private readonly float[] _morphTotal;
    private readonly float[] _morphSum;
    private readonly float[] _morphAdd;
    private readonly float[] _sample = new float[4];

    /// <summary>Creates a pose of <paramref name="skeleton"/> in its rest pose.</summary>
    public SkeletonPose(Skeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        Skeleton = skeleton;
        var count = skeleton.JointCount;
        LocalPosition = new Vector3[count];
        LocalRotation = new Quaternion[count];
        LocalScale = new Vector3[count];
        Model = new Matrix4x4[count];
        ModelRotation = new Quaternion[count];
        Skin = new Matrix4x4[count];
        Morph = new float[skeleton.MorphTargets.Length];
        _trackOf = new int[count];
        _affected = new bool[count];
        _total = new float[count];
        _sumPosition = new Vector3[count];
        _sumScale = new Vector3[count];
        _sumRotation = new Vector4[count];
        _first = new Quaternion[count];
        _hasFirst = new bool[count];
        _morphTotal = new float[Morph.Length];
        _morphSum = new float[Morph.Length];
        _morphAdd = new float[Morph.Length];
        Reset();
    }

    /// <summary>The skeleton the pose is of.</summary>
    public Skeleton Skeleton { get; }

    /// <summary>The translation of each joint relative to its parent.</summary>
    public Vector3[] LocalPosition { get; }

    /// <summary>The rotation of each joint relative to its parent.</summary>
    public Quaternion[] LocalRotation { get; }

    /// <summary>The scale of each joint relative to its parent.</summary>
    public Vector3[] LocalScale { get; }

    /// <summary>The matrix of each joint in the skeleton's model space.</summary>
    public Matrix4x4[] Model { get; }

    /// <summary>The rotation of each joint in model space, kept next to <see cref="Model"/> for the solvers.</summary>
    public Quaternion[] ModelRotation { get; }

    /// <summary>The skin matrix of each joint: its inverse bind matrix times its <see cref="Model"/> matrix. It is the Skin Palette the vertex stage reads.</summary>
    public Matrix4x4[] Skin { get; }

    /// <summary>The weight of each morph target of the skeleton.</summary>
    public float[] Morph { get; }

    /// <summary>Puts the pose in the skeleton's rest pose with all morph weights zero.</summary>
    public void Reset()
    {
        var joints = Skeleton.Joints;
        for (var j = 0; j < joints.Length; j++)
        {
            LocalPosition[j] = joints[j].Position;
            LocalRotation[j] = joints[j].Rotation;
            LocalScale[j] = joints[j].Scale;
        }

        Array.Clear(Morph);
        ForwardKinematics();
    }

    /// <summary>Rebuilds <see cref="Model"/>, <see cref="ModelRotation"/> and <see cref="Skin"/> from the local values. Run it after changing <see cref="LocalPosition"/>, <see cref="LocalRotation"/> or <see cref="LocalScale"/>.</summary>
    public void ForwardKinematics()
    {
        var joints = Skeleton.Joints;
        for (var j = 0; j < joints.Length; j++)
        {
            var local = Matrix4x4.CreateScale(LocalScale[j]) * Matrix4x4.CreateFromQuaternion(LocalRotation[j]) * Matrix4x4.CreateTranslation(LocalPosition[j]);
            var parent = joints[j].Parent;
            if (parent < 0)
            {
                Model[j] = local;
                ModelRotation[j] = LocalRotation[j];
            }
            else
            {
                Model[j] = local * Model[parent];
                ModelRotation[j] = Quaternion.Concatenate(LocalRotation[j], ModelRotation[parent]);
            }

            Skin[j] = joints[j].InverseBind * Model[j];
        }
    }

    /// <summary>Rebuilds the pose from <paramref name="layers"/>, then its matrices.</summary>
    public void Evaluate(ReadOnlySpan<PoseLayer> layers)
    {
        var joints = Skeleton.Joints;
        var count = joints.Length;
        Array.Clear(_total);
        Array.Clear(_sumPosition);
        Array.Clear(_sumScale);
        Array.Clear(_sumRotation);
        Array.Clear(_hasFirst);
        Array.Clear(_morphTotal);
        Array.Clear(_morphSum);
        Array.Clear(_morphAdd);

        foreach (var layer in layers)
        {
            if (layer.Additive || !(layer.Weight > 0) || layer.Clip is null)
            {
                continue;
            }

            Bind(layer);
            var time = (float)layer.Clip.Wrap(layer.Time);
            var binding = layer.Clip.BindTo(Skeleton);
            var tracks = layer.Clip.JointTracks;
            for (var j = 0; j < count; j++)
            {
                if (!_affected[j])
                {
                    continue;
                }

                var position = joints[j].Position;
                var rotation = joints[j].Rotation;
                var scale = joints[j].Scale;
                if (_trackOf[j] >= 0)
                {
                    SampleJoint(tracks[_trackOf[j]], time, ref position, ref rotation, ref scale);
                }

                _total[j] += layer.Weight;
                _sumPosition[j] += layer.Weight * position;
                _sumScale[j] += layer.Weight * scale;
                var sign = !_hasFirst[j] || Quaternion.Dot(_first[j], rotation) >= 0 ? 1f : -1f;
                if (!_hasFirst[j])
                {
                    _first[j] = rotation;
                    _hasFirst[j] = true;
                }

                _sumRotation[j] += layer.Weight * sign * new Vector4(rotation.X, rotation.Y, rotation.Z, rotation.W);
            }

            var morphs = layer.Clip.MorphTracks;
            for (var i = 0; i < morphs.Length; i++)
            {
                var slot = binding.Morphs[i];
                if (slot >= 0)
                {
                    _morphTotal[slot] += layer.Weight;
                    _morphSum[slot] += layer.Weight * morphs[i].Weights.SampleScalar(time);
                }
            }
        }

        for (var j = 0; j < count; j++)
        {
            var position = joints[j].Position;
            var rotation = joints[j].Rotation;
            var scale = joints[j].Scale;
            if (_total[j] > 0)
            {
                var f = MathF.Min(1f, _total[j]);
                var blended = Vector4.Normalize(_sumRotation[j]);
                var rest = new Vector4(rotation.X, rotation.Y, rotation.Z, rotation.W);
                var side = Vector4.Dot(rest, blended) < 0 ? -1f : 1f;
                var mixed = Vector4.Normalize((1 - f) * rest + f * side * blended);
                rotation = new Quaternion(mixed.X, mixed.Y, mixed.Z, mixed.W);
                position += (_sumPosition[j] / _total[j] - position) * f;
                scale += (_sumScale[j] / _total[j] - scale) * f;
            }

            LocalPosition[j] = position;
            LocalRotation[j] = rotation;
            LocalScale[j] = scale;
        }

        foreach (var layer in layers)
        {
            if (!layer.Additive || !(layer.Weight > 0) || layer.Clip is null)
            {
                continue;
            }

            Bind(layer);
            var time = (float)layer.Clip.Wrap(layer.Time);
            var binding = layer.Clip.BindTo(Skeleton);
            var tracks = layer.Clip.JointTracks;
            for (var j = 0; j < count; j++)
            {
                if (!_affected[j] || _trackOf[j] < 0)
                {
                    continue;
                }

                var position = joints[j].Position;
                var rotation = joints[j].Rotation;
                var scale = joints[j].Scale;
                SampleJoint(tracks[_trackOf[j]], time, ref position, ref rotation, ref scale);
                LocalPosition[j] += layer.Weight * (position - joints[j].Position);
                LocalScale[j] += layer.Weight * (scale - joints[j].Scale);
                var delta = Quaternion.Concatenate(Quaternion.Inverse(joints[j].Rotation), rotation);
                LocalRotation[j] = Quaternion.Concatenate(LocalRotation[j], Quaternion.Slerp(Quaternion.Identity, delta, layer.Weight));
            }

            var morphs = layer.Clip.MorphTracks;
            for (var i = 0; i < morphs.Length; i++)
            {
                var slot = binding.Morphs[i];
                if (slot >= 0)
                {
                    _morphAdd[slot] += layer.Weight * morphs[i].Weights.SampleScalar(time);
                }
            }
        }

        for (var m = 0; m < Morph.Length; m++)
        {
            Morph[m] = (_morphTotal[m] > 0 ? _morphSum[m] / _morphTotal[m] * MathF.Min(1f, _morphTotal[m]) : 0f) + _morphAdd[m];
        }

        ForwardKinematics();
    }

    /// <summary>Fills the per-joint track table and the mask of one layer.</summary>
    private void Bind(in PoseLayer layer)
    {
        var binding = layer.Clip.BindTo(Skeleton);
        Array.Fill(_trackOf, -1);
        for (var i = 0; i < binding.Joints.Length; i++)
        {
            if (binding.Joints[i] >= 0)
            {
                _trackOf[binding.Joints[i]] = i;
            }
        }

        var joints = Skeleton.Joints;
        for (var j = 0; j < joints.Length; j++)
        {
            _affected[j] = layer.MaskRoot < 0 || j == layer.MaskRoot || (joints[j].Parent >= 0 && _affected[joints[j].Parent]);
        }
    }

    private void SampleJoint(in JointTrack track, float time, ref Vector3 position, ref Quaternion rotation, ref Vector3 scale)
    {
        if (track.Position is { } p)
        {
            p.Sample(time, _sample);
            position = new Vector3(_sample[0], _sample[1], _sample[2]);
        }

        if (track.Rotation is { } r)
        {
            r.Sample(time, _sample);
            rotation = new Quaternion(_sample[0], _sample[1], _sample[2], _sample[3]);
        }

        if (track.Scale is { } s)
        {
            s.Sample(time, _sample);
            scale = new Vector3(_sample[0], _sample[1], _sample[2]);
        }
    }
}
