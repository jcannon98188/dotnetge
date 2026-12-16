using System;
using System.Numerics;

namespace DotNetGE.Animation.Cases;

/// <summary>
/// The skeleton of the IK Cases (ADR 0028): a root, a three-joint arm (shoulder, elbow, wrist) with bones of 0.5 and 0.4 metres, a six-joint tentacle whose five bones are 0.3 metres each, and a head, all with unit
/// scale so that turning a joint turns everything below it rigidly, and rest rotations that bend every chain so no solver starts from a straight line. The chains: <c>arm</c> (two-bone), <c>tentacle</c> and
/// <c>tentacle-limited</c> (CCD, the second with a limit of <see cref="Limit"/> radians on each joint) and <c>gaze</c> (look-at along +Z).
/// </summary>
internal static class IkSkeleton
{
    public const int Root = 0;
    public const int Shoulder = 1;
    public const int Elbow = 2;
    public const int Wrist = 3;
    public const int TentacleBase = 4;
    public const int TentacleTip = 9;
    public const int Head = 10;

    public const float Upper = 0.5f;
    public const float Lower = 0.4f;
    public const float TentacleBone = 0.3f;
    public const float Limit = 0.35f;

    public static Skeleton Create()
    {
        (string Name, int Parent, Vector3 Position, Vector3 Axis, float Degrees)[] rest =
        [
            ("root", -1, Vector3.Zero, Vector3.UnitY, 0),
            ("shoulder", 0, new Vector3(0, 1.5f, 0), Vector3.UnitZ, 30),
            ("elbow", 1, new Vector3(Upper, 0, 0), Vector3.UnitY, -40),
            ("wrist", 2, new Vector3(Lower, 0, 0), Vector3.UnitX, 20),
            ("tentacle0", 0, new Vector3(1, 0, 0), Vector3.UnitZ, 10),
            ("tentacle1", 4, new Vector3(0, TentacleBone, 0), Vector3.UnitZ, 10),
            ("tentacle2", 5, new Vector3(0, TentacleBone, 0), Vector3.UnitX, 10),
            ("tentacle3", 6, new Vector3(0, TentacleBone, 0), Vector3.UnitZ, -10),
            ("tentacle4", 7, new Vector3(0, TentacleBone, 0), Vector3.UnitX, 10),
            ("tentacle5", 8, new Vector3(0, TentacleBone, 0), Vector3.UnitZ, 10),
            ("head", 0, new Vector3(0, 2, 0), Vector3.UnitY, 15),
        ];

        var models = new Matrix4x4[rest.Length];
        var joints = new JointDefinition[rest.Length];
        for (var i = 0; i < rest.Length; i++)
        {
            var r = rest[i];
            var q = Quaternion.CreateFromAxisAngle(r.Axis, r.Degrees * MathF.PI / 180f);
            var local = Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(r.Position);
            models[i] = r.Parent < 0 ? local : local * models[r.Parent];
            Matrix4x4.Invert(models[i], out var inverseBind);
            joints[i] = new JointDefinition(r.Name, r.Parent, r.Position, q, Vector3.One, inverseBind);
        }

        IkChain[] chains =
        [
            new("arm", IkSolverKind.TwoBone, [Shoulder, Elbow, Wrist]),
            new("tentacle", IkSolverKind.Ccd, [4, 5, 6, 7, 8, 9]),
            new("tentacle-limited", IkSolverKind.Ccd, [4, 5, 6, 7, 8, 9], [Limit, Limit, Limit, Limit, Limit]),
            new("gaze", IkSolverKind.LookAt, [Head], aimAxis: Vector3.UnitZ),
        ];
        return new Skeleton(joints, chains: chains);
    }

    public static IkChain Chain(Skeleton skeleton, string name) => skeleton.FindChain(NameHash.Of(name)) ?? throw new InvalidOperationException($"no chain {name}");
}
