using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DotNetGE.Ecs;
using DotNetGE.Physics;
using DotNetGE.Systems;

namespace DotNetGE.Physics2D;

/// <summary>
/// The Physics Scene of one World (ADR 0019): derived state, never in a Snapshot. It holds the dynamics engine and the maps between Entities and engine ids, is
/// reconciled with the World's Components at the start of every step, and is thrown away and rebuilt when it cannot be trusted any more (a Snapshot restore creates a
/// new World, so a new Scene; a Prediction re-run starts a new Scene, and the first live step after it does too). Rebuilding costs one step of warm starting.
/// </summary>
internal sealed class PhysicsScene2D
{
    private static readonly ConditionalWeakTable<World, PhysicsScene2D> Scenes = new();

    private readonly Dictionary<Entity, BodyRecord> _bodies = [];
    private readonly Dictionary<Entity, ShapeRecord> _shapes = [];
    private readonly Dictionary<Entity, JointRecord> _joints = [];
    private readonly List<BodyRecord> _bodyOrder = [];
    private readonly List<ShapeRecord> _shapeOrder = [];
    private readonly List<JointRecord> _jointOrder = [];
    private readonly List<Entity> _bodyEntities = [];
    private readonly List<Entity> _colliderEntities = [];
    private readonly List<Entity> _jointEntities = [];
    private readonly List<Entity> _settingsEntities = [];
    private readonly List<ContactEvent> _events = [];
    private PhysicsWorld2D? _engine;
    private PhysicsSettings2D _applied;
    private bool _reRunMode;
    private bool _simd;
    private long _lastTick = long.MinValue;
    private int _stamp;

    /// <summary>The Scene of <paramref name="world"/>, created empty on first use.</summary>
    public static PhysicsScene2D For(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        return Scenes.GetValue(world, static _ => new PhysicsScene2D());
    }

    /// <summary>The Contact Events of the last live step.</summary>
    public ReadOnlySpan<ContactEvent> Events => System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_events);

    /// <summary>True once the Scene has an engine (a step or a query has built it).</summary>
    public bool HasEngine => _engine is not null;

    /// <summary>The engine, built from the World's Components when the Scene has none yet.</summary>
    public PhysicsWorld2D Engine(World world)
    {
        if (_engine is null)
        {
            Rebuild(world, reRun: false);
        }

        return _engine!;
    }

    /// <summary>Turns an engine query hit into the public hit.</summary>
    public PhysicsHit2D Convert(in QueryHit2D raw)
    {
        var collider = EntityOf(raw.UserData);
        return new PhysicsHit2D(collider, BodyOfCollider(collider), raw.Point, raw.Normal, raw.Fraction);
    }

    /// <summary>Turns the first <paramref name="count"/> engine hits into public hits; returns how many were written.</summary>
    public int Convert(QueryHit2D[] raw, int count, Span<PhysicsHit2D> hits)
    {
        var n = Math.Min(count, hits.Length);
        for (var i = 0; i < n; i++)
        {
            hits[i] = Convert(in raw[i]);
        }

        return n;
    }

    /// <summary>The Entity a shape id belongs to, from the user data the engine hands back.</summary>
    public static Entity EntityOf(long userData) => new((ulong)userData);

    /// <summary>The Body Entity a Collider Entity is attached to.</summary>
    public Entity BodyOfCollider(Entity collider) => _shapes.TryGetValue(collider, out var shape) ? shape.BodyEntity : default;

    /// <summary>Runs one step of the Physics Scene of <paramref name="world"/>: reconcile, step, write back, publish Events.</summary>
    public static void Step(World world) => For(world).StepCore(world);

    private void StepCore(World world)
    {
        var reRun = SystemContext.IsReRun;
        var tick = SystemContext.Time.Tick;
        StepProfile2D.BeginStep();
        var lap = StepProfile2D.Start();
        Gather(world);
        var settings = ReadSettings(world);
        var simd = settings.DisableSimd == 0;
        lap = StepProfile2D.Lap(StepPhase2D.Gather, lap);

        var rebuild = _engine is null
            || _reRunMode != reRun
            || _simd != simd
            || (reRun && tick != _lastTick + 1);
        if (rebuild)
        {
            Rebuild(world, reRun, settings);
        }
        else
        {
            if (!BitEqual(in settings, in _applied))
            {
                _engine!.SetSettings(settings);
                _applied = settings;
            }

            Reconcile(world, reRun);
        }

        lap = StepProfile2D.Lap(StepPhase2D.Reconcile, lap);
        PushState(world);
        lap = StepProfile2D.Lap(StepPhase2D.PushState, lap);
        var step = settings.TimeStep;
        if (!(step > 0f))
        {
            step = reRun ? (float)SystemContext.Time.FixedStep.TotalSeconds : 1f / 60f;
        }

        if (!(step > 0f))
        {
            step = 1f / 60f;
        }

        // Nothing in the ECS layer reads the engine's contact list (queries and events come from the engine itself), so the Scene does not ask for it.
        _engine!.Step(step, collectContacts: false);
        _lastTick = reRun ? tick : long.MinValue;
        lap = StepProfile2D.Start();
        PullState(world, reRun);
        lap = StepProfile2D.Lap(StepPhase2D.PullState, lap);
        if (!reRun)
        {
            PublishEvents();
            StepProfile2D.Lap(StepPhase2D.PublishEvents, lap);
        }
    }

    private void Rebuild(World world, bool reRun, PhysicsSettings2D? settings = null)
    {
        if (settings is null)
        {
            Gather(world);
        }

        var applied = settings ?? ReadSettings(world);
        _bodies.Clear();
        _shapes.Clear();
        _joints.Clear();
        _bodyOrder.Clear();
        _shapeOrder.Clear();
        _jointOrder.Clear();
        _simd = applied.DisableSimd == 0;
        _engine = new PhysicsWorld2D(applied, _simd);
        _applied = applied;
        _reRunMode = reRun;
        Reconcile(world, reRun);
    }

    /// <summary>Lists the Entities of the three Component kinds and the settings carriers, each in Entity order.</summary>
    private void Gather(World world)
    {
        _bodyEntities.Clear();
        _colliderEntities.Clear();
        _jointEntities.Clear();
        _settingsEntities.Clear();
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            if (archetype.EntityCount == 0)
            {
                continue;
            }

            var hasBody = archetype.Has(Body2D.Descriptor);
            var hasCollider = archetype.Has(Collider2D.Descriptor);
            var hasJoint = archetype.Has(Joint2D.Descriptor);
            var hasSettings = archetype.Has(PhysicsSettings2D.Descriptor);
            if (!hasBody && !hasCollider && !hasJoint && !hasSettings)
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                foreach (var entity in archetype.GetChunk(c).Entities)
                {
                    if (hasBody)
                    {
                        _bodyEntities.Add(entity);
                    }

                    if (hasCollider)
                    {
                        _colliderEntities.Add(entity);
                    }

                    if (hasJoint)
                    {
                        _jointEntities.Add(entity);
                    }

                    if (hasSettings)
                    {
                        _settingsEntities.Add(entity);
                    }
                }
            }
        }

        SortByEntity(_bodyEntities);
        SortByEntity(_colliderEntities);
        SortByEntity(_jointEntities);
        SortByEntity(_settingsEntities);
    }

    /// <summary>
    /// Puts <paramref name="entities"/> in Entity order. Chunks keep Entities in the order they arrived in, which is Entity order for a World that only creates, so the common case is a
    /// list that is already sorted: one pass finds that out and skips the sort. A list is never ordered any other way than by the unique Entity, so the result is the same either way.
    /// </summary>
    private static void SortByEntity(List<Entity> entities)
    {
        for (var i = 1; i < entities.Count; i++)
        {
            if (EntityOrder(entities[i - 1], entities[i]) > 0)
            {
                entities.Sort(EntityOrder);
                return;
            }
        }
    }

    private static int EntityOrder(Entity a, Entity b)
    {
        var byIndex = a.Index.CompareTo(b.Index);
        return byIndex != 0 ? byIndex : a.Generation.CompareTo(b.Generation);
    }

    private PhysicsSettings2D ReadSettings(World world)
    {
        var settings = _settingsEntities.Count > 0 ? world.Get<PhysicsSettings2D>(_settingsEntities[0]) : PhysicsSettings2D.Default();
        if (settings.SubStepCount < 1)
        {
            settings.SubStepCount = 4;
        }

        return settings;
    }

    /// <summary>Brings the engine's bodies, shapes and joints in line with the Components: creates what is new, recreates what changed, destroys what is gone.</summary>
    private void Reconcile(World world, bool reRun)
    {
        var engine = _engine!;
        _stamp++;

        // The Scene knows how many Bodies, Shapes and joints it is about to keep, so the engine's pools are sized for them before the first is created, and a step after warm-up grows none.
        engine.Reserve(_bodyEntities.Count, _colliderEntities.Count, _jointEntities.Count);

        foreach (var entity in _bodyEntities)
        {
            if (!world.Has<Pose2D>(entity))
            {
                throw new PhysicsException2D($"{entity} has a Body2D but no Pose2D: add the pose the Body starts at.");
            }

            var body = world.Get<Body2D>(entity);
            var pose = world.Get<Pose2D>(entity);
            var frozen = reRun && body.Type != BodyType.Static && !world.Has<Predicted>(entity);
            if (_bodies.TryGetValue(entity, out var record))
            {
                if (record.Frozen != frozen || !SameDefinition(in record.Definition, in body))
                {
                    DestroyBody(record);
                    record = null;
                }
            }

            if (record is null)
            {
                record = new BodyRecord
                {
                    Entity = entity,
                    Id = engine.CreateBody(body, pose, UserData(entity), frozen),
                    Definition = body,
                    Frozen = frozen,
                    LastPose = pose,
                    LastBody = body,
                };
                _bodies.Add(entity, record);
                _bodyOrder.Add(record);
            }

            record.Stamp = _stamp;
        }

        foreach (var entity in _colliderEntities)
        {
            var collider = world.Get<Collider2D>(entity);
            var owner = collider.Body.IsNull ? entity : collider.Body;
            if (!world.IsAlive(owner))
            {
                continue;
            }

            if (!_bodies.TryGetValue(owner, out var body))
            {
                throw new PhysicsException2D($"The Collider2D on {entity} belongs to {owner}, which has no Body2D.");
            }

            Validate(entity, in collider);
            if (_shapes.TryGetValue(entity, out var shape) && (shape.Body != body || !BitEqual(in shape.Definition, in collider)))
            {
                DestroyShape(shape);
                shape = null;
            }

            if (shape is null)
            {
                shape = new ShapeRecord
                {
                    Entity = entity,
                    Body = body,
                    BodyEntity = owner,
                    Id = engine.CreateShape(body.Id, WithBodyEvents(in collider, body.Definition.Flags), UserData(entity)),
                    Definition = collider,
                };
                _shapes.Add(entity, shape);
                _shapeOrder.Add(shape);
                body.Shapes.Add(shape);
            }

            shape.Stamp = _stamp;
        }

        foreach (var entity in _jointEntities)
        {
            var joint = world.Get<Joint2D>(entity);
            if (!world.IsAlive(joint.BodyA) || !world.IsAlive(joint.BodyB))
            {
                continue;
            }

            if (!_bodies.TryGetValue(joint.BodyA, out var a) || !_bodies.TryGetValue(joint.BodyB, out var b))
            {
                throw new PhysicsException2D($"The Joint2D on {entity} connects {joint.BodyA} and {joint.BodyB}, and both need a Body2D.");
            }

            if (_joints.TryGetValue(entity, out var record) && (record.A != a || record.B != b || !BitEqual(in record.Definition, in joint)))
            {
                DestroyJoint(record);
                record = null;
            }

            if (record is null)
            {
                record = new JointRecord
                {
                    Entity = entity,
                    A = a,
                    B = b,
                    Id = engine.CreateJoint(joint, a.Id, b.Id, UserData(entity)),
                    Definition = joint,
                };
                _joints.Add(entity, record);
                _jointOrder.Add(record);
                a.Joints.Add(record);
                b.Joints.Add(record);
            }

            record.Stamp = _stamp;
        }

        // Whatever the Components no longer describe goes, joints first so a Body is never destroyed under a live joint record.
        for (var i = _jointOrder.Count - 1; i >= 0; i--)
        {
            if (_jointOrder[i].Stamp != _stamp || _jointOrder[i].Dead)
            {
                DestroyJoint(_jointOrder[i]);
            }
        }

        for (var i = _shapeOrder.Count - 1; i >= 0; i--)
        {
            if (_shapeOrder[i].Stamp != _stamp || _shapeOrder[i].Dead)
            {
                DestroyShape(_shapeOrder[i]);
            }
        }

        for (var i = _bodyOrder.Count - 1; i >= 0; i--)
        {
            if (_bodyOrder[i].Stamp != _stamp)
            {
                DestroyBody(_bodyOrder[i]);
            }
        }
    }

    private void DestroyJoint(JointRecord record)
    {
        if (record.Dead)
        {
            return;
        }

        record.Dead = true;
        _engine!.DestroyJoint(record.Id);
        _joints.Remove(record.Entity);
        _jointOrder.Remove(record);
        record.A.Joints.Remove(record);
        record.B.Joints.Remove(record);
    }

    private void DestroyShape(ShapeRecord record)
    {
        if (record.Dead)
        {
            return;
        }

        record.Dead = true;
        if (!record.Body.Dead)
        {
            _engine!.DestroyShape(record.Id);
        }

        _shapes.Remove(record.Entity);
        _shapeOrder.Remove(record);
        record.Body.Shapes.Remove(record);
    }

    private void DestroyBody(BodyRecord record)
    {
        if (record.Dead)
        {
            return;
        }

        for (var i = record.Joints.Count - 1; i >= 0; i--)
        {
            DestroyJoint(record.Joints[i]);
        }

        record.Dead = true;
        for (var i = record.Shapes.Count - 1; i >= 0; i--)
        {
            var shape = record.Shapes[i];
            shape.Dead = true;
            _shapes.Remove(shape.Entity);
            _shapeOrder.Remove(shape);
        }

        record.Shapes.Clear();
        _engine!.DestroyBody(record.Id);
        _bodies.Remove(record.Entity);
        _bodyOrder.Remove(record);
    }

    /// <summary>Hands the engine every Component value that differs from what the engine last produced: a rewind, a teleport, a wake-up, a changed velocity.</summary>
    private void PushState(World world)
    {
        var engine = _engine!;
        foreach (var record in _bodyOrder)
        {
            var pose = world.Get<Pose2D>(record.Entity);
            var body = world.Get<Body2D>(record.Entity);
            if (BitEqual(in pose, in record.LastPose) && DynamicStateEqual(in body, in record.LastBody))
            {
                continue;
            }

            engine.SetBodyState(record.Id, pose, body);
            record.LastPose = pose;
            record.LastBody = body;
        }
    }

    /// <summary>Writes the simulated pose, velocities, sleep time and awake flag of every moving Body back to its Components.</summary>
    private void PullState(World world, bool reRun)
    {
        var engine = _engine!;
        foreach (var record in _bodyOrder)
        {
            if (record.Frozen || record.Definition.Type == BodyType.Static)
            {
                continue;
            }

            if (reRun && !world.Has<Predicted>(record.Entity))
            {
                continue;
            }

            engine.GetBodyState(record.Id, out var pose, out var state);
            ref var body = ref world.Get<Body2D>(record.Entity);
            var awake = state.IsAwake ? BodyFlags.Awake : BodyFlags.None;
            if (!BitEqual(in pose, in record.LastPose))
            {
                world.Get<Pose2D>(record.Entity) = pose;
            }

            body.LinearVelocity = state.LinearVelocity;
            body.AngularVelocity = state.AngularVelocity;
            body.SleepTime = state.SleepTime;
            body.Flags = (body.Flags & ~BodyFlags.Awake) | awake;
            record.LastPose = pose;
            record.LastBody = body;
        }
    }

    private void PublishEvents()
    {
        _events.Clear();
        foreach (var e in _engine!.Events)
        {
            _events.Add(new ContactEvent(e.Kind, EntityOf(e.UserDataA), EntityOf(e.UserDataB)));
        }
    }

    private static void Validate(Entity entity, in Collider2D collider)
    {
        if (collider.Shape == ColliderShape2D.Polygon && (collider.Count < 3 || collider.Count > 8))
        {
            throw new PhysicsException2D($"The polygon Collider2D on {entity} has {collider.Count} points; it needs 3 to 8.");
        }

        if (!(collider.Radius >= 0f) || float.IsInfinity(collider.Radius))
        {
            throw new PhysicsException2D($"The Collider2D on {entity} has the radius {collider.Radius}; it must be finite and not negative.");
        }

        if (collider.Shape is ColliderShape2D.Circle or ColliderShape2D.Capsule && !(collider.Radius > 0f))
        {
            throw new PhysicsException2D($"The {collider.Shape} Collider2D on {entity} needs a radius above zero.");
        }
    }

    /// <summary>The Body's event opt-ins apply to each of its Colliders: the engine looks only at the Collider's flags.</summary>
    private static Collider2D WithBodyEvents(in Collider2D collider, BodyFlags body)
    {
        var result = collider;
        if ((body & BodyFlags.ContactEvents) != 0)
        {
            result.Flags |= ColliderFlags.ContactEvents;
        }

        if ((body & BodyFlags.SensorEvents) != 0)
        {
            result.Flags |= ColliderFlags.SensorEvents;
        }

        return result;
    }

    private static long UserData(Entity entity) => unchecked((long)entity.Value);

    private static bool SameDefinition(in Body2D a, in Body2D b) =>
        a.Type == b.Type
        && (a.Flags & ~BodyFlags.Awake) == (b.Flags & ~BodyFlags.Awake)
        && a.LinearDamping.Equals(b.LinearDamping)
        && a.AngularDamping.Equals(b.AngularDamping)
        && a.GravityScale.Equals(b.GravityScale)
        && a.SleepThreshold.Equals(b.SleepThreshold);

    private static bool DynamicStateEqual(in Body2D a, in Body2D b) =>
        a.Flags == b.Flags
        && a.LinearVelocity == b.LinearVelocity
        && a.AngularVelocity.Equals(b.AngularVelocity)
        && a.SleepTime.Equals(b.SleepTime)
        && a.LinearDamping.Equals(b.LinearDamping)
        && a.AngularDamping.Equals(b.AngularDamping)
        && a.GravityScale.Equals(b.GravityScale)
        && a.SleepThreshold.Equals(b.SleepThreshold);

    private static bool BitEqual<T>(in T a, in T b)
        where T : unmanaged =>
        MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in a)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in b)));

    private sealed class BodyRecord
    {
        public Entity Entity;
        public int Id;
        public Body2D Definition;
        public bool Frozen;
        public Pose2D LastPose;
        public Body2D LastBody;
        public int Stamp;
        public bool Dead;
        public readonly List<ShapeRecord> Shapes = [];
        public readonly List<JointRecord> Joints = [];
    }

    private sealed class ShapeRecord
    {
        public Entity Entity;
        public BodyRecord Body = null!;
        public Entity BodyEntity;
        public int Id;
        public Collider2D Definition;
        public int Stamp;
        public bool Dead;
    }

    private sealed class JointRecord
    {
        public Entity Entity;
        public BodyRecord A = null!;
        public BodyRecord B = null!;
        public int Id;
        public Joint2D Definition;
        public int Stamp;
        public bool Dead;
    }
}
