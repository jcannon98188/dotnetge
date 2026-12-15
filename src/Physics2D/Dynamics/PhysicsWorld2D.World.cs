// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of the world state of world.c / world.h: the arrays, id pools, settings and the helper accessors.

using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using DotNetGE.Physics;

namespace DotNetGE.Physics2D;

internal sealed partial class PhysicsWorld2D
{
    private const int GraphColorCount = 12;
    private const int OverflowIndex = GraphColorCount - 1;
    private const int DynamicColorCount = GraphColorCount - 1;

    private static readonly BodyState IdentityBodyState = new() { DeltaRotation = new Rot(1.0f, 0.0f) };

    private readonly bool _useSimd;

    // id pools
    private readonly IdPool _bodyIdPool = new();
    private readonly IdPool _shapeIdPool = new();
    private readonly IdPool _contactIdPool = new();
    private readonly IdPool _jointIdPool = new();
    private readonly IdPool _islandIdPool = new();
    private readonly IdPool _solverSetIdPool = new();

    // arrays indexed by id
    private readonly StructList<Body> _bodies = new(16);
    private readonly StructList<Shape> _shapes = new(16);
    private readonly StructList<Contact> _contactList = new(16);
    private readonly StructList<Joint> _joints = new(16);
    private readonly StructList<Island> _islands = new(8);
    private readonly List<SolverSet> _solverSets = new(8);
    private readonly List<Sensor> _sensors = new(4);

    private readonly BroadPhase _broadPhase = new();
    private readonly GraphColor[] _colors = new GraphColor[GraphColorCount];

    // settings (b2WorldDef)
    private Vec2 _gravity;
    private int _subStepCount;
    private float _restitutionThreshold;
    private float _maxLinearSpeed;
    private float _maxContactPushSpeed;
    private float _contactHertz;
    private float _contactDampingRatio;
    private float _jointHertz;
    private float _jointDampingRatio;
    private bool _enableSleep;
    private bool _enableContinuous;
    private bool _enableWarmStarting = true;

    // step state
    private int _splitIslandId = Constants.NullIndex;
    private int _endEventArrayIndex;
    private float _invH;
    private float _contactSpeed;

    public PhysicsWorld2D(in PhysicsSettings2D settings, bool useSimd)
    {
        _useSimd = useSimd;
        InitializeContactRegisters();

        for (int i = 0; i < OverflowIndex; ++i)
        {
            _colors[i] = new GraphColor(16);
        }

        _colors[OverflowIndex] = new GraphColor(0);

        // the static, disabled and awake sets
        for (int i = 0; i < 3; ++i)
        {
            var set = new SolverSet { SetIndex = _solverSetIdPool.Alloc() };
            _solverSets.Add(set);
        }

        ApplySettings(settings);
        _enableSleep = settings.EnableSleep != 0;
        _enableContinuous = settings.EnableContinuous != 0;
    }

    /// <summary>Applies new settings (gravity, substeps, thresholds) from the next step on.</summary>
    /// <remarks>
    /// Maps to b2WorldDef: Gravity, RestitutionThreshold, MaximumLinearSpeed, ContactHertz, ContactDampingRatio, ContactPushMaxVelocity (maxContactPushSpeed), JointHertz,
    /// JointDampingRatio, EnableSleep and EnableContinuous. SubStepCount is the b2World_Step sub step count. Turning sleep off wakes every sleeping set (b2World_EnableSleeping).
    /// TimeStep and DisableSimd have no meaning inside the engine.
    /// </remarks>
    public void SetSettings(in PhysicsSettings2D settings)
    {
        ApplySettings(settings);
        ApplyJointTuning();
        bool enableSleep = settings.EnableSleep != 0;
        if (enableSleep != _enableSleep)
        {
            _enableSleep = enableSleep;
            if (enableSleep == false)
            {
                int setCount = _solverSets.Count;
                for (int i = SetType.FirstSleeping; i < setCount; ++i)
                {
                    if (_solverSets[i].BodySims.Count > 0)
                    {
                        WakeSolverSet(i);
                    }
                }
            }
        }

        _enableContinuous = settings.EnableContinuous != 0;
    }

    private void ApplySettings(in PhysicsSettings2D settings)
    {
        _gravity = ToVec(settings.Gravity);
        _subStepCount = settings.SubStepCount;
        _restitutionThreshold = settings.RestitutionThreshold;
        _maxLinearSpeed = settings.MaximumLinearSpeed;
        _maxContactPushSpeed = settings.ContactPushMaxVelocity;
        _contactHertz = settings.ContactHertz;
        _contactDampingRatio = settings.ContactDampingRatio;
        _jointHertz = settings.JointHertz;
        _jointDampingRatio = settings.JointDampingRatio;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vec2 ToVec(Vector2 v) => new(v.X, v.Y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector2 ToVector2(Vec2 v) => new(v.X, v.Y);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref BodySim GetBodySim(in Body body) => ref _solverSets[body.SetIndex].BodySims.Data[body.LocalIndex];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Xform GetBodyTransformQuick(in Body body) => _solverSets[body.SetIndex].BodySims.Data[body.LocalIndex].Transform;

    /// <summary>The body state of an awake body, or a null reference when the body is not awake (b2GetBodyState returns NULL).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref BodyState GetBodyState(in Body body)
    {
        if (body.SetIndex == SetType.Awake)
        {
            return ref _solverSets[SetType.Awake].BodyStates.Data[body.LocalIndex];
        }

        return ref Unsafe.NullRef<BodyState>();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ShouldQueryCollide(in Filter shapeFilter, CollisionFilter query)
    {
        return (shapeFilter.CategoryBits & query.Mask) != 0 && (shapeFilter.MaskBits & query.Categories) != 0;
    }

    /// <summary>The struct of one constraint graph colour (b2GraphColor): the bodies already used by the colour and its contact and joint sims.</summary>
    private sealed class GraphColor
    {
        public readonly BitSet BodySet;
        public readonly StructList<ContactSim> ContactSims = new();
        public readonly StructList<JointSim> JointSims = new();

        public GraphColor(int bodyCapacity)
        {
            if (bodyCapacity > 0)
            {
                bodyCapacity = bodyCapacity < 8 ? 8 : bodyCapacity;
                BodySet = new BitSet(bodyCapacity);
                BodySet.SetBitCountAndClear(bodyCapacity);
            }
            else
            {
                BodySet = new BitSet(0);
            }
        }
    }
}
