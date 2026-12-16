using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DotNetGE.Ecs;
using DotNetGE.Physics;
using DotNetGE.Systems;

namespace DotNetGE.Physics3D;

/// <summary>
/// The Physics Scene of one World (ADR 0019): derived state, never in a Snapshot. It holds the dynamics engine and the maps between Entities and engine bodies, is
/// reconciled with the World's Components at the start of every step, and is thrown away and rebuilt when it cannot be trusted any more (a Snapshot restore creates a
/// new World, so a new Scene; a Prediction re-run starts a new Scene, and the first live step after it does too). Rebuilding costs one step of warm starting.
/// </summary>
internal sealed class PhysicsScene3D
{
    private static readonly ConditionalWeakTable<World, PhysicsScene3D> Scenes = new();

    private static readonly Comparison<Entity> ByEntity = static (a, b) =>
    {
        var byIndex = a.Index.CompareTo(b.Index);
        return byIndex != 0 ? byIndex : a.Generation.CompareTo(b.Generation);
    };

    private static readonly Comparison<ColliderEntry> ByOwner = static (a, b) =>
    {
        var c = ByEntity(a.Owner, b.Owner);
        return c != 0 ? c : ByEntity(a.Entity, b.Entity);
    };

    private readonly Dictionary<Entity, BodyRecord> _bodies = [];
    private readonly Dictionary<Entity, ColliderInfo> _colliders = [];
    private readonly Dictionary<Entity, JointRecord> _joints = [];
    private readonly List<BodyRecord> _bodyOrder = [];
    private readonly List<JointRecord> _jointOrder = [];
    private readonly List<Entity> _bodyEntities = [];
    private readonly List<Entity> _colliderEntities = [];
    private readonly List<Entity> _jointEntities = [];
    private readonly List<Entity> _settingsEntities = [];
    private readonly List<ColliderEntry> _entries = [];
    private readonly List<ContactEvent> _events = [];
    private readonly List<QueryHit3D> _hits = [];
    private readonly List<ShapeInstance> _overlaps = [];
    private readonly List<ContactPlane3D> _planes = [];
    private PhysicsWorld3D? _engine;
    private PhysicsSettings3D _applied;
    private bool _reRunMode;
    private bool _simd;
    private long _lastTick = long.MinValue;
    private int _stamp;

    /// <summary>The Scene of <paramref name="world"/>, created empty on first use.</summary>
    public static PhysicsScene3D For(World world)
    {
        ArgumentNullException.ThrowIfNull(world);
        return Scenes.GetValue(world, static _ => new PhysicsScene3D());
    }

    /// <summary>The Contact Events of the last live step.</summary>
    public ReadOnlySpan<ContactEvent> Events => CollectionsMarshal.AsSpan(_events);

    /// <summary>The engine, built from the World's Components when the Scene has none yet.</summary>
    public PhysicsWorld3D Engine(World world)
    {
        if (_engine is null)
        {
            Rebuild(world, reRun: false);
        }

        return _engine!;
    }

    /// <summary>The Entity a shape belongs to, from the user data the engine hands back.</summary>
    public static Entity EntityOf(long userData) => new((ulong)userData);

    /// <summary>The Body Entity a Collider Entity is attached to; the null Entity for one the Scene does not know.</summary>
    public Entity BodyOfCollider(Entity collider) => _colliders.TryGetValue(collider, out var info) ? info.BodyEntity : default;

    /// <summary>Turns an engine query hit into the public hit.</summary>
    public PhysicsHit3D Convert(in QueryHit3D raw)
    {
        var collider = EntityOf(raw.Shape.UserData);
        return new PhysicsHit3D(collider, BodyOfCollider(collider), raw.Point, raw.Normal, raw.Fraction);
    }

    /// <summary>Runs one step of the Physics Scene of <paramref name="world"/>: reconcile, step, write back, publish Events.</summary>
    public static void Step(World world) => For(world).StepCore(world);

    public bool RayCastClosest(World world, Vector3 origin, Vector3 translation, CollisionFilter filter, out PhysicsHit3D hit)
    {
        hit = default;
        if (!(translation.LengthSquared() > 0f))
        {
            return false;
        }

        Engine(world).RayCast(origin, translation, filter, _hits);
        if (_hits.Count == 0)
        {
            return false;
        }

        hit = Convert(_hits[0]);
        return true;
    }

    public int RayCastAll(World world, Vector3 origin, Vector3 translation, CollisionFilter filter, Span<PhysicsHit3D> hits)
    {
        if (!(translation.LengthSquared() > 0f))
        {
            return 0;
        }

        Engine(world).RayCast(origin, translation, filter, _hits);
        var n = Math.Min(_hits.Count, hits.Length);
        for (var i = 0; i < n; i++)
        {
            hits[i] = Convert(_hits[i]);
        }

        return n;
    }

    public int OverlapBox(World world, Vector3 lower, Vector3 upper, CollisionFilter filter, Span<PhysicsHit3D> hits)
    {
        Engine(world).OverlapBox(new Aabb(Jm.Min(lower, upper), Jm.Max(lower, upper)), filter, _overlaps);
        return CopyOverlaps(hits);
    }

    public int OverlapShape(World world, in Collider3D shape, in Pose3D pose, CollisionFilter filter, Span<PhysicsHit3D> hits)
    {
        var query = QueryShape(in shape);
        var xf = QueryTransform(in shape, in pose);
        Engine(world).OverlapShape(query, xf, filter, _overlaps);
        return CopyOverlaps(hits);
    }

    public bool CastShape(World world, in Collider3D shape, in Pose3D pose, Vector3 translation, CollisionFilter filter, out PhysicsHit3D hit)
    {
        hit = default;
        var query = QueryShape(in shape);
        var xf = QueryTransform(in shape, in pose);
        if (!Engine(world).CastShape(query, xf, translation, filter, out var raw))
        {
            return false;
        }

        hit = Convert(in raw);
        return true;
    }

    /// <summary>The surfaces within <paramref name="maxSeparation"/> of a capsule: the planes the character controller slides along.</summary>
    public List<ContactPlane3D> CollectPlanes(World world, CapsuleShape3D capsule, Vector3 center, float maxSeparation, CollisionFilter filter)
    {
        Engine(world).CollidePlanes(capsule, new Xf(center, Quaternion.Identity), maxSeparation, filter, _planes);
        return _planes;
    }

    private int CopyOverlaps(Span<PhysicsHit3D> hits)
    {
        var n = Math.Min(_overlaps.Count, hits.Length);
        for (var i = 0; i < n; i++)
        {
            var collider = EntityOf(_overlaps[i].UserData);
            hits[i] = new PhysicsHit3D(collider, BodyOfCollider(collider), Vector3.Zero, Vector3.Zero, 0f);
        }

        return n;
    }

    private static ConvexShape3D QueryShape(in Collider3D c)
    {
        if (c.Shape == ColliderShape3D.Mesh)
        {
            throw new PhysicsException3D("A mesh Collider3D cannot be used as the shape of a query: use a sphere, box, capsule or convex hull.");
        }

        return (ConvexShape3D)MakeShape(default, in c);
    }

    private static Xf QueryTransform(in Collider3D c, in Pose3D pose)
    {
        var q = Jm.Normalize(pose.Rotation);
        return new Xf(pose.Position + Jm.Rotate(q, c.LocalPosition), Jm.Mul(q, Jm.Normalize(c.LocalRotation)));
    }

    private void StepCore(World world)
    {
        var reRun = SystemContext.IsReRun;
        var tick = SystemContext.Time.Tick;
        Gather(world);
        var settings = ReadSettings(world);
        var simd = settings.DisableSimd == 0;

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
                Apply(_engine!, in settings);
                _applied = settings;
            }

            Reconcile(world, reRun);
        }

        PushState(world);
        var step = settings.TimeStep;
        if (!(step > 0f))
        {
            step = reRun ? (float)SystemContext.Time.FixedStep.TotalSeconds : 1f / 60f;
        }

        if (!(step > 0f))
        {
            step = 1f / 60f;
        }

        _engine!.Step(step);
        _lastTick = reRun ? tick : long.MinValue;
        PullState(world, reRun);
        if (!reRun)
        {
            PublishEvents();
        }
    }

    private void Rebuild(World world, bool reRun, PhysicsSettings3D? settings = null)
    {
        if (settings is null)
        {
            Gather(world);
        }

        var applied = settings ?? ReadSettings(world);
        _bodies.Clear();
        _colliders.Clear();
        _joints.Clear();
        _bodyOrder.Clear();
        _jointOrder.Clear();
        _simd = applied.DisableSimd == 0;
        _engine = new PhysicsWorld3D(applied.Gravity, _simd);
        Apply(_engine, in applied);
        _applied = applied;
        _reRunMode = reRun;
        Reconcile(world, reRun);
    }

    private static void Apply(PhysicsWorld3D engine, in PhysicsSettings3D settings)
    {
        engine.Gravity = settings.Gravity;
        engine.Settings.VelocitySteps = settings.VelocitySteps > 0 ? settings.VelocitySteps : 10;
        engine.Settings.PositionSteps = settings.PositionSteps > 0 ? settings.PositionSteps : 2;
        engine.EnableSleep = settings.EnableSleep != 0;
        engine.EnableContinuous = settings.EnableContinuous != 0;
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

            var hasBody = archetype.Has(Body3D.Descriptor);
            var hasCollider = archetype.Has(Collider3D.Descriptor);
            var hasJoint = archetype.Has(Joint3D.Descriptor);
            var hasSettings = archetype.Has(PhysicsSettings3D.Descriptor);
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

        _bodyEntities.Sort(ByEntity);
        _colliderEntities.Sort(ByEntity);
        _jointEntities.Sort(ByEntity);
        _settingsEntities.Sort(ByEntity);
    }

    private PhysicsSettings3D ReadSettings(World world) =>
        _settingsEntities.Count > 0 ? world.Get<PhysicsSettings3D>(_settingsEntities[0]) : PhysicsSettings3D.Default();

    /// <summary>Brings the engine's bodies, shapes and joints in line with the Components: creates what is new, recreates what changed, destroys what is gone.</summary>
    private void Reconcile(World world, bool reRun)
    {
        var engine = _engine!;
        _stamp++;

        // The Colliders, grouped by the Entity of the Body they belong to, in Entity order.
        _entries.Clear();
        foreach (var entity in _colliderEntities)
        {
            var collider = world.Get<Collider3D>(entity);
            var owner = collider.Body.IsNull ? entity : collider.Body;
            if (world.IsAlive(owner))
            {
                _entries.Add(new ColliderEntry(owner, entity, collider));
            }
        }

        _entries.Sort(ByOwner);

        var next = 0;
        foreach (var entity in _bodyEntities)
        {
            if (next < _entries.Count && ByEntity(_entries[next].Owner, entity) < 0)
            {
                throw new PhysicsException3D($"The Collider3D on {_entries[next].Entity} belongs to {_entries[next].Owner}, which has no Body3D.");
            }

            var start = next;
            while (next < _entries.Count && _entries[next].Owner == entity)
            {
                next++;
            }

            var body = world.Get<Body3D>(entity);
            if ((body.Flags & BodyFlags3D.Disabled) != 0)
            {
                continue;
            }

            if (!world.Has<Pose3D>(entity))
            {
                throw new PhysicsException3D($"{entity} has a Body3D but no Pose3D: add the pose the Body starts at.");
            }

            var pose = world.Get<Pose3D>(entity);
            var frozen = reRun && body.Type != BodyType.Static && !world.Has<Predicted>(entity);
            if (_bodies.TryGetValue(entity, out var record))
            {
                if (record.Frozen != frozen || !SameDefinition(in record.Definition, in body) || !SameColliders(record.Colliders, _entries, start, next - start))
                {
                    DestroyBody(record);
                    record = null;
                }
            }

            if (record is null)
            {
                record = CreateBody(engine, entity, in body, in pose, _entries.GetRange(start, next - start), frozen);
            }

            record.Stamp = _stamp;
        }

        if (next < _entries.Count)
        {
            throw new PhysicsException3D($"The Collider3D on {_entries[next].Entity} belongs to {_entries[next].Owner}, which has no Body3D.");
        }

        foreach (var entity in _jointEntities)
        {
            var joint = world.Get<Joint3D>(entity);
            if (!world.IsAlive(joint.BodyA) || !world.IsAlive(joint.BodyB))
            {
                continue;
            }

            if (!_bodies.TryGetValue(joint.BodyA, out var a) || !_bodies.TryGetValue(joint.BodyB, out var b))
            {
                if (world.Has<Body3D>(joint.BodyA) && world.Has<Body3D>(joint.BodyB))
                {
                    continue;
                }

                throw new PhysicsException3D($"The Joint3D on {entity} connects {joint.BodyA} and {joint.BodyB}, and both need a Body3D.");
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
                    Joint = MakeJoint(entity, in joint, a.Rigid, b.Rigid),
                    Definition = joint,
                };
                engine.Add(record.Joint);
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

        for (var i = _bodyOrder.Count - 1; i >= 0; i--)
        {
            if (_bodyOrder[i].Stamp != _stamp)
            {
                DestroyBody(_bodyOrder[i]);
            }
        }
    }

    private BodyRecord CreateBody(PhysicsWorld3D engine, Entity entity, in Body3D body, in Pose3D pose, List<ColliderEntry> colliders, bool frozen)
    {
        var type = frozen ? BodyType.Static : body.Type;
        var rigid = new RigidBody(type, pose.Position, pose.Rotation)
        {
            UserData = UserData(entity),
            LinearDamping = body.LinearDamping,
            AngularDamping = body.AngularDamping,
            GravityScale = body.GravityScale,
            FixedRotation = (body.Flags & BodyFlags3D.FixedRotation) != 0,
            Bullet = (body.Flags & BodyFlags3D.Bullet) != 0,
            AllowSleeping = (body.Flags & BodyFlags3D.DisableSleep) == 0,
        };
        foreach (var entry in colliders)
        {
            var c = entry.Collider;
            Validate(entry.Entity, in c, type);
            var flags = c.Flags;
            if ((body.Flags & BodyFlags3D.ContactEvents) != 0)
            {
                flags |= ColliderFlags3D.ContactEvents;
            }

            if ((body.Flags & BodyFlags3D.SensorEvents) != 0)
            {
                flags |= ColliderFlags3D.SensorEvents;
            }

            rigid.AddShape(MakeShape(entry.Entity, in c), c.LocalPosition, c.LocalRotation, c.Density, c.Material, c.Filter, (c.Flags & ColliderFlags3D.Sensor) != 0, UserData(entry.Entity));
            _colliders[entry.Entity] = new ColliderInfo(entity, flags);
        }

        rigid.UpdateMass();
        engine.Add(rigid);
        var record = new BodyRecord
        {
            Entity = entity,
            Rigid = rigid,
            Definition = body,
            Frozen = frozen,
            Colliders = colliders,
            LastPose = default,
            LastBody = default,
        };

        // Make the very first push set the engine body to the Components' state.
        record.LastBody.Type = (BodyType)255;
        _bodies.Add(entity, record);
        _bodyOrder.Add(record);
        return record;
    }

    private void DestroyJoint(JointRecord record)
    {
        if (record.Dead)
        {
            return;
        }

        record.Dead = true;
        _engine!.Remove(record.Joint);
        _joints.Remove(record.Entity);
        _jointOrder.Remove(record);
        record.A.Joints.Remove(record);
        record.B.Joints.Remove(record);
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
        foreach (var entry in record.Colliders)
        {
            _colliders.Remove(entry.Entity);
        }

        _engine!.Remove(record.Rigid);
        _bodies.Remove(record.Entity);
        _bodyOrder.Remove(record);
    }

    /// <summary>Hands the engine every Component value that differs from what the engine last produced: a rewind, a teleport, a wake-up, a changed velocity.</summary>
    private void PushState(World world)
    {
        foreach (var record in _bodyOrder)
        {
            var pose = world.Get<Pose3D>(record.Entity);
            var body = world.Get<Body3D>(record.Entity);
            if (BitEqual(in pose, in record.LastPose) && DynamicStateEqual(in body, in record.LastBody))
            {
                continue;
            }

            var rigid = record.Rigid;
            rigid.SetOrigin(pose.Position, pose.Rotation);
            rigid.LinearDamping = body.LinearDamping;
            rigid.AngularDamping = body.AngularDamping;
            rigid.GravityScale = body.GravityScale;
            if (rigid.Type == BodyType.Static)
            {
                rigid.LinearVelocity = Vector3.Zero;
                rigid.AngularVelocity = Vector3.Zero;
            }
            else
            {
                rigid.LinearVelocity = body.LinearVelocity;
                rigid.AngularVelocity = body.AngularVelocity;
            }

            var awake = (body.Flags & BodyFlags3D.Awake) != 0;
            if (awake && !rigid.IsAwake)
            {
                rigid.IsAwake = true;
                rigid.ResetSleepTest();
            }
            else if (!awake && rigid.IsAwake && rigid.Type == BodyType.Dynamic)
            {
                rigid.IsAwake = false;
                rigid.LinearVelocity = Vector3.Zero;
                rigid.AngularVelocity = Vector3.Zero;
            }

            // A Body that falls asleep keeps the full sleep time in its Component; an awake Body cannot have reached it, so writing Awake over a sleeping Body starts the test afresh.
            rigid.SleepTime = awake && body.SleepTime >= _engine!.Settings.TimeBeforeSleep ? 0f : body.SleepTime;
            record.LastPose = pose;
            record.LastBody = body;
        }
    }

    /// <summary>Writes the simulated pose, velocities, sleep time and awake flag of every moving Body back to its Components.</summary>
    private void PullState(World world, bool reRun)
    {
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

            var rigid = record.Rigid;
            var pose = new Pose3D { Position = rigid.Origin, Rotation = rigid.Rotation };
            ref var body = ref world.Get<Body3D>(record.Entity);
            if (!BitEqual(in pose, in record.LastPose))
            {
                world.Get<Pose3D>(record.Entity) = pose;
            }

            body.LinearVelocity = rigid.LinearVelocity;
            body.AngularVelocity = rigid.AngularVelocity;
            body.SleepTime = rigid.SleepTime;
            body.Flags = (body.Flags & ~BodyFlags3D.Awake) | (rigid.IsAwake ? BodyFlags3D.Awake : BodyFlags3D.None);
            record.LastPose = pose;
            record.LastBody = body;
        }
    }

    private void PublishEvents()
    {
        _events.Clear();
        foreach (var e in _engine!.Events)
        {
            var entityA = EntityOf(e.A.UserData);
            var entityB = EntityOf(e.B.UserData);
            if (!_colliders.TryGetValue(entityA, out var a) || !_colliders.TryGetValue(entityB, out var b))
            {
                continue;
            }

            switch (e.Kind)
            {
                case ContactEventKind.BeginContact or ContactEventKind.EndContact:
                    if (((a.Flags | b.Flags) & ColliderFlags3D.ContactEvents) != 0)
                    {
                        _events.Add(new ContactEvent(e.Kind, entityA, entityB));
                    }

                    break;
                default:
                    // The Sensor comes first, then its visitor; the visitor has to ask for Sensor events as well.
                    if ((a.Flags & b.Flags & ColliderFlags3D.SensorEvents) != 0)
                    {
                        _events.Add(e.A.Sensor ? new ContactEvent(e.Kind, entityA, entityB) : new ContactEvent(e.Kind, entityB, entityA));
                    }

                    break;
            }
        }
    }

    private static void Validate(Entity entity, in Collider3D c, BodyType bodyType)
    {
        switch (c.Shape)
        {
            case ColliderShape3D.Sphere when !(c.Radius > 0f) || float.IsInfinity(c.Radius):
                throw new PhysicsException3D($"The sphere Collider3D on {entity} has the radius {c.Radius}; it must be above zero and finite.");
            case ColliderShape3D.Box when !(c.HalfExtents.X > 0f && c.HalfExtents.Y > 0f && c.HalfExtents.Z > 0f) || !float.IsFinite(c.HalfExtents.X + c.HalfExtents.Y + c.HalfExtents.Z):
                throw new PhysicsException3D($"The box Collider3D on {entity} has the half extents {c.HalfExtents}; every one must be above zero and finite.");
            case ColliderShape3D.Capsule when !(c.Radius > 0f) || !(c.HalfHeight >= 0f) || !float.IsFinite(c.Radius + c.HalfHeight):
                throw new PhysicsException3D($"The capsule Collider3D on {entity} has the radius {c.Radius} and half height {c.HalfHeight}; the radius must be above zero and the half height not negative.");
            case ColliderShape3D.Mesh when bodyType == BodyType.Dynamic:
                throw new PhysicsException3D($"The mesh Collider3D on {entity} is on a dynamic Body; a mesh has no volume, so use it on a static or kinematic Body.");
        }

        if (!(c.Density >= 0f) || float.IsInfinity(c.Density))
        {
            throw new PhysicsException3D($"The Collider3D on {entity} has the density {c.Density}; it must be finite and not negative.");
        }
    }

    private static Shape3D MakeShape(Entity entity, in Collider3D c)
    {
        switch (c.Shape)
        {
            case ColliderShape3D.Sphere:
                return new SphereShape3D(c.Radius);
            case ColliderShape3D.Box:
                return new BoxShape3D(c.HalfExtents);
            case ColliderShape3D.Capsule:
                return new CapsuleShape3D(c.HalfHeight, c.Radius);
            case ColliderShape3D.ConvexHull:
            {
                var shape = CollisionAssets3D.Find(c.Asset);
                return shape as HullShape3D
                    ?? throw new PhysicsException3D($"The convex hull Collider3D on {entity} names the asset {c.Asset}, which is not a registered convex hull: register it with CollisionAssets3D.RegisterHull first.");
            }

            case ColliderShape3D.Mesh:
            {
                var shape = CollisionAssets3D.Find(c.Asset);
                return shape as MeshShape3D
                    ?? throw new PhysicsException3D($"The mesh Collider3D on {entity} names the asset {c.Asset}, which is not a registered mesh: register it with CollisionAssets3D.RegisterMesh first.");
            }

            default:
                throw new PhysicsException3D($"The Collider3D on {entity} has the unknown shape {(byte)c.Shape}.");
        }
    }

    private static JointConstraint MakeJoint(Entity entity, in Joint3D j, RigidBody a, RigidBody b)
    {
        var kind = j.Kind switch
        {
            JointKind3D.Point => JointKind.Point,
            JointKind3D.Hinge => JointKind.Hinge,
            JointKind3D.Slider => JointKind.Slider,
            JointKind3D.Fixed => JointKind.Fixed,
            JointKind3D.Distance => JointKind.Distance,
            JointKind3D.Cone => JointKind.Cone,
            _ => throw new PhysicsException3D($"The Joint3D on {entity} has the unknown kind {(byte)j.Kind}."),
        };
        var axial = j.Kind is JointKind3D.Hinge or JointKind3D.Slider or JointKind3D.Cone;
        if (axial && !(j.LocalAxisA.LengthSquared() > 1e-12f))
        {
            throw new PhysicsException3D($"The {j.Kind} Joint3D on {entity} needs LocalAxisA, the axis in the first Body's space.");
        }

        if (j.Kind == JointKind3D.Distance && !(j.Length >= 0f))
        {
            throw new PhysicsException3D($"The distance Joint3D on {entity} has the length {j.Length}; it must not be negative.");
        }

        var axisA = axial ? Jm.Normalize(j.LocalAxisA) : Vector3.UnitZ;
        var axisB = j.LocalAxisB.LengthSquared() > 1e-12f ? Jm.Normalize(j.LocalAxisB) : axisA;
        var normalA = Perpendicular(axisA, j.LocalNormalA);
        var normalB = j.LocalNormalB.LengthSquared() > 1e-12f ? Perpendicular(axisB, j.LocalNormalB) : (j.LocalAxisB.LengthSquared() > 1e-12f ? Perpendicular(axisB, Vector3.Zero) : normalA);
        var reference = Jm.Normalize(j.ReferenceRotation);
        var limit = (j.Flags & JointFlags3D.Limit) != 0;
        var definition = JointDefinition.New(kind);
        definition.HasLimits = limit && j.Kind is JointKind3D.Hinge or JointKind3D.Slider;
        definition.MinLimit = j.Lower;
        definition.MaxLimit = j.Upper;
        definition.HasMotor = (j.Flags & JointFlags3D.MotorEnabled) != 0;
        definition.MotorSpeed = j.MotorSpeed;
        definition.MotorMaxForce = j.MaxMotorForce;
        definition.ConeHalfAngle = j.ConeHalfAngle;
        if (j.Kind == JointKind3D.Distance && limit)
        {
            definition.MinDistance = j.Lower;
            definition.MaxDistance = j.Upper;
        }

        var frames = new JointFrames
        {
            Anchor1 = j.LocalAnchorA - a.LocalCom,
            Anchor2 = j.LocalAnchorB - b.LocalCom,
            Axis1 = axisA,
            Axis2 = axisB,
            Normal1 = normalA,
            Normal2 = normalB,
            InitialRotation = reference,
            RestDistance = j.Length,
        };
        return new Joint(a, b, definition, frames) { CollideConnected = (j.Flags & JointFlags3D.CollideConnected) != 0 };
    }

    /// <summary>A unit vector perpendicular to <paramref name="axis"/>: <paramref name="hint"/> with its axial part removed, or any perpendicular when the hint is zero or parallel.</summary>
    private static Vector3 Perpendicular(Vector3 axis, Vector3 hint)
    {
        if (hint.LengthSquared() > 1e-12f)
        {
            var h = Jm.Normalize(hint);
            if (MathF.Abs(Jm.Dot(h, axis)) < 0.999f)
            {
                return Jm.Normalize(h - (axis * Jm.Dot(h, axis)));
            }
        }

        return Jm.Normalize(Jm.Perpendicular(axis));
    }

    private static long UserData(Entity entity) => unchecked((long)entity.Value);

    private static bool SameDefinition(in Body3D a, in Body3D b) =>
        a.Type == b.Type && (a.Flags & ~BodyFlags3D.Awake) == (b.Flags & ~BodyFlags3D.Awake);

    private static bool SameColliders(List<ColliderEntry> a, List<ColliderEntry> all, int start, int count)
    {
        if (a.Count != count)
        {
            return false;
        }

        for (var i = 0; i < count; i++)
        {
            var x = a[i].Collider;
            var y = all[start + i].Collider;
            if (a[i].Entity != all[start + i].Entity || !BitEqual(in x, in y))
            {
                return false;
            }
        }

        return true;
    }

    private static bool DynamicStateEqual(in Body3D a, in Body3D b) =>
        a.Type == b.Type
        && a.Flags == b.Flags
        && a.LinearVelocity == b.LinearVelocity
        && a.AngularVelocity == b.AngularVelocity
        && a.SleepTime.Equals(b.SleepTime)
        && a.LinearDamping.Equals(b.LinearDamping)
        && a.AngularDamping.Equals(b.AngularDamping)
        && a.GravityScale.Equals(b.GravityScale);

    private static bool BitEqual<T>(in T a, in T b)
        where T : unmanaged =>
        MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in a)).SequenceEqual(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in b)));

    private readonly record struct ColliderEntry(Entity Owner, Entity Entity, Collider3D Collider);

    private readonly record struct ColliderInfo(Entity BodyEntity, ColliderFlags3D Flags);

    private sealed class BodyRecord
    {
        public Entity Entity;
        public RigidBody Rigid = null!;
        public Body3D Definition;
        public bool Frozen;
        public Pose3D LastPose;
        public Body3D LastBody;
        public List<ColliderEntry> Colliders = [];
        public int Stamp;
        public bool Dead;
        public readonly List<JointRecord> Joints = [];
    }

    private sealed class JointRecord
    {
        public Entity Entity;
        public BodyRecord A = null!;
        public BodyRecord B = null!;
        public JointConstraint Joint = null!;
        public Joint3D Definition;
        public int Stamp;
        public bool Dead;
    }
}
