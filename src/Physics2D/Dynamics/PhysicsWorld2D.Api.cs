// The facade of the world: the members the ECS layer is written against. Box2D's public functions (b2CreateBody, b2CreateShape, b2World_Step, ...) are in the other partial files.

using System;
using System.Numerics;
using DotNetGE.Physics;
using static DotNetGE.Physics2D.MathFunctions;

namespace DotNetGE.Physics2D;

internal sealed partial class PhysicsWorld2D
{
    /// <summary>
    /// Creates a body (b2CreateBody). Maps Body2D to b2BodyDef: the type, the Awake flag (a body that never sleeps is always created awake), DisableSleep, FixedRotation, Bullet,
    /// AllowFastRotation, the Disabled flag, velocities, damping, gravity scale and sleep threshold. <paramref name="frozen"/> builds a static body. Body ids are the Box2D body ids
    /// (a LIFO id pool), so they are reused in a deterministic order. Not implemented: kinematic bodies are Box2D's own (they move by velocity), and Body2D has no way to ask for
    /// motion locks or a name.
    /// </summary>
    public int CreateBody(in Body2D body, in Pose2D pose, long userData, bool frozen)
    {
        return CreateBodyInternal(in body, in pose, userData, frozen);
    }

    /// <summary>Destroys a body with its shapes, contacts and joints (b2DestroyBody). Shape and joint ids of the body become invalid.</summary>
    public void DestroyBody(int bodyId)
    {
        DestroyBodyInternal(bodyId);
    }

    /// <summary>
    /// Attaches a shape to a body (b2CreateCircleShape / CapsuleShape / PolygonShape / SegmentShape and, for ChainSegment, one link of a chain) and updates the body's mass.
    /// Mapping to b2ShapeDef: density, friction, restitution, rolling resistance, the filter (categories, mask, group), the Sensor flag, ContactEvents and SensorEvents (read only from
    /// <see cref="Collider2D.Flags"/>, never from the body). A capsule whose axis is shorter than the
    /// linear slop becomes a circle at its midpoint; a polygon is the convex hull of its points rounded by the radius.
    /// </summary>
    /// <exception cref="ArgumentException">The polygon has no valid hull, or the segment is shorter than the linear slop.</exception>
    public int CreateShape(int bodyId, in Collider2D collider, long userData)
    {
        ref Body body = ref _bodies.Data[bodyId];

        ShapeDef def = ShapeDef.Default();
        def.Density = collider.Density;
        def.Friction = collider.Material.Friction;
        def.Restitution = collider.Material.Restitution;
        def.RollingResistance = collider.Material.RollingResistance;
        def.TangentSpeed = 0.0f;
        def.Filter = new Filter { CategoryBits = collider.Filter.Categories, MaskBits = collider.Filter.Mask, GroupIndex = collider.Filter.Group };
        def.UserData = userData;
        def.IsSensor = (collider.Flags & ColliderFlags.Sensor) != 0;
        def.EnableSensorEvents = (collider.Flags & ColliderFlags.SensorEvents) != 0;
        def.EnableContactEvents = (collider.Flags & ColliderFlags.ContactEvents) != 0;
        def.InvokeContactCreation = true;

        Shape geometry = default;
        switch (collider.Shape)
        {
            case ColliderShape2D.Circle:
                geometry.Type = ShapeType.Circle;
                geometry.Circle.Center = ToVec(collider.Points[0]);
                geometry.Circle.Radius = collider.Radius;
                break;
            case ColliderShape2D.Capsule:
            {
                Vec2 c1 = ToVec(collider.Points[0]);
                Vec2 c2 = ToVec(collider.Points[1]);
                if (DistanceSquared(c1, c2) <= Constants.LinearSlop * Constants.LinearSlop)
                {
                    geometry.Type = ShapeType.Circle;
                    geometry.Circle.Center = Lerp(c1, c2, 0.5f);
                    geometry.Circle.Radius = collider.Radius;
                }
                else
                {
                    geometry.Type = ShapeType.Capsule;
                    geometry.Capsule.Center1 = c1;
                    geometry.Capsule.Center2 = c2;
                    geometry.Capsule.Radius = collider.Radius;
                }

                break;
            }

            case ColliderShape2D.Polygon:
            {
                Vec2Array8 points = default;
                int count = collider.Count < 0 ? 0 : (collider.Count > Constants.MaxPolygonVertices ? Constants.MaxPolygonVertices : collider.Count);
                for (int i = 0; i < count; ++i)
                {
                    points[i] = ToVec(collider.Points[i]);
                }

                ReadOnlySpan<Vec2> span = points;
                Hull hull = HullFunctions.ComputeHull(span, count);
                if (hull.Count == 0)
                {
                    throw new ArgumentException("The polygon points have no valid convex hull.", nameof(collider));
                }

                geometry.Type = ShapeType.Polygon;
                geometry.Polygon = GeometryFunctions.MakePolygon(in hull, collider.Radius);
                break;
            }

            case ColliderShape2D.Segment:
            {
                Vec2 p1 = ToVec(collider.Points[0]);
                Vec2 p2 = ToVec(collider.Points[1]);
                if (DistanceSquared(p1, p2) <= Constants.LinearSlop * Constants.LinearSlop)
                {
                    throw new ArgumentException("The segment is shorter than the linear slop.", nameof(collider));
                }

                geometry.Type = ShapeType.Segment;
                geometry.Segment.Point1 = p1;
                geometry.Segment.Point2 = p2;
                break;
            }

            case ColliderShape2D.ChainSegment:
            {
                Vec2 p1 = ToVec(collider.Points[1]);
                Vec2 p2 = ToVec(collider.Points[2]);
                if (DistanceSquared(p1, p2) <= Constants.LinearSlop * Constants.LinearSlop)
                {
                    throw new ArgumentException("The chain segment is shorter than the linear slop.", nameof(collider));
                }

                geometry.Type = ShapeType.ChainSegment;
                geometry.ChainSegment.Ghost1 = ToVec(collider.Points[0]);
                geometry.ChainSegment.Segment.Point1 = p1;
                geometry.ChainSegment.Segment.Point2 = p2;
                geometry.ChainSegment.Ghost2 = ToVec(collider.Points[3]);
                geometry.ChainSegment.ChainId = Constants.NullIndex;
                break;
            }

            default:
                throw new ArgumentException("Unknown collider shape.", nameof(collider));
        }

        Xform transform = GetBodyTransformQuick(in body);
        int shapeId = CreateShapeInternal(ref body, transform, in def, in geometry);
        UpdateBodyMassData(ref body);
        return shapeId;
    }

    /// <summary>Destroys a shape and updates the mass of its body (b2DestroyShape with updateBodyMass). Sleeping bodies touching the shape are woken.</summary>
    public void DestroyShape(int shapeId)
    {
        ref Shape shape = ref _shapes.Data[shapeId];
        ref Body body = ref _bodies.Data[shape.BodyId];
        DestroyShapeInternal(ref shape, ref body, true);
        UpdateBodyMassData(ref body);
    }

    /// <summary>
    /// Overwrites the state of a body from Components. Every body takes the pose (b2Body_SetTransform: the shapes' proxies move, contacts are re-evaluated by the next step, accumulated
    /// impulses are kept). Static and frozen bodies stop there. For the others: the Awake flag wakes a sleeping body (b2Body_SetAwake) or puts an awake one to sleep after the velocities
    /// are set; velocities (b2Body_SetLinearVelocity / SetAngularVelocity), linear and angular damping, gravity scale, sleep threshold, the sleep time, DisableSleep (b2Body_EnableSleep),
    /// Bullet, AllowFastRotation and FixedRotation (b2Body_SetFixedRotation) follow the Body2D. The body type cannot be changed.
    /// </summary>
    public void SetBodyState(int bodyId, in Pose2D pose, in Body2D state)
    {
        ref Body body = ref _bodies.Data[bodyId];

        SetTransformInternal(ref body, ToVec(pose.Position), new Rot(pose.Cos, pose.Sin));

        BodyType type = body.Def.Type;
        if (body.Type == BodyType.Static || body.Frozen)
        {
            return;
        }

        bool wantAwake = (state.Flags & BodyFlags.Awake) != 0;
        bool enableSleep = (state.Flags & BodyFlags.DisableSleep) == 0;

        if (enableSleep == false)
        {
            // b2Body_EnableSleep(false) wakes the body
            body.EnableSleep = false;
            WakeBody(ref body);
        }
        else
        {
            body.EnableSleep = true;
        }

        if (wantAwake)
        {
            WakeBody(ref body);
        }

        body.SleepThreshold = state.SleepThreshold;
        body.SleepTime = state.SleepTime;

        bool fixedRotation = (state.Flags & BodyFlags.FixedRotation) != 0;
        if (fixedRotation != body.FixedRotation)
        {
            body.FixedRotation = fixedRotation;
            ref BodyState fixedState = ref GetBodyState(body);
            if (System.Runtime.CompilerServices.Unsafe.IsNullRef(ref fixedState) == false)
            {
                fixedState.AngularVelocity = 0.0f;
            }

            UpdateBodyMassData(ref body);
        }

        ref BodySim bodySim = ref GetBodySim(body);
        bodySim.LinearDamping = state.LinearDamping;
        bodySim.AngularDamping = state.AngularDamping;
        bodySim.GravityScale = state.GravityScale;
        bodySim.IsBullet = (state.Flags & BodyFlags.Bullet) != 0;
        bodySim.AllowFastRotation = (state.Flags & BodyFlags.AllowFastRotation) != 0;

        if (body.SetIndex == SetType.Awake)
        {
            ref BodyState bodyState = ref GetBodyState(body);
            bodyState.LinearVelocity = ToVec(state.LinearVelocity);
            bodyState.AngularVelocity = body.FixedRotation ? 0.0f : state.AngularVelocity;
        }

        if (wantAwake == false && body.SetIndex == SetType.Awake)
        {
            SetAwakeInternal(ref body, false);
        }

        body.Def = state;
        body.Def.Type = type;
    }

    /// <summary>
    /// Reads a body: the pose of its transform, and from the simulation the velocities (zero for a sleeping body), the sleep time and the Awake flag. Damping, gravity scale, sleep
    /// threshold and the other flags are returned as given by CreateBody or the last SetBodyState; a static or frozen body returns everything as given.
    /// </summary>
    public void GetBodyState(int bodyId, out Pose2D pose, out Body2D state)
    {
        ref Body body = ref _bodies.Data[bodyId];
        ref BodySim bodySim = ref GetBodySim(body);

        pose = default;
        pose.Position = ToVector2(bodySim.Transform.P);
        pose.Cos = bodySim.Transform.Q.C;
        pose.Sin = bodySim.Transform.Q.S;

        state = body.Def;
        if (body.Type == BodyType.Static || body.Frozen)
        {
            return;
        }

        state.SleepTime = body.SleepTime;
        if (body.SetIndex == SetType.Awake)
        {
            ref BodyState bodyState = ref GetBodyState(body);
            state.LinearVelocity = ToVector2(bodyState.LinearVelocity);
            state.AngularVelocity = bodyState.AngularVelocity;
            state.Flags |= BodyFlags.Awake;
        }
        else
        {
            state.LinearVelocity = Vector2.Zero;
            state.AngularVelocity = 0.0f;
            state.Flags &= ~BodyFlags.Awake;
        }
    }

    /// <summary>
    /// Advances the world by one b2World_Step with the sub step count of the settings, then rebuilds <see cref="Events"/> and <see cref="Contacts"/>.
    /// </summary>
    public void Step(float deltaSeconds) => Step(deltaSeconds, collectContacts: true);

    /// <summary>
    /// Advances the world by one b2World_Step and rebuilds <see cref="Events"/>. <see cref="Contacts"/> is rebuilt only when <paramref name="collectContacts"/> is true; otherwise it is
    /// left empty. The simulation is the same either way: the contact list is read back from the solver state, it never feeds it. The ECS layer reads only the events, so it asks for none.
    /// </summary>
    public void Step(float deltaSeconds, bool collectContacts)
    {
        StepInternal(deltaSeconds, _subStepCount);
        RebuildOutputs(collectContacts);
    }

    /// <summary>
    /// The events of the last step: begin contacts, end contacts, sensor begin, sensor end, each group in Box2D's order. A contact event is reported when either shape has
    /// <see cref="ColliderFlags.ContactEvents"/>; a sensor event when the visitor shape has <see cref="ColliderFlags.SensorEvents"/>. Valid until the next step or body change.
    /// </summary>
    public ReadOnlySpan<ShapeEvent2D> Events => _events.Data.AsSpan(0, _events.Count);

    /// <summary>The touching contacts (manifold with at least one point) after the last step, ordered by contact id. Valid until the next step.</summary>
    public ReadOnlySpan<ContactInfo2D> Contacts => _contactInfos.Data.AsSpan(0, _contactInfos.Count);

    /// <summary>Reads the mass, local centre of mass and rotational inertia of a body (b2Body_GetMassData), for tests.</summary>
    internal void GetMassData(int bodyId, out float mass, out Vector2 localCenter, out float rotationalInertia)
    {
        ref Body body = ref _bodies.Data[bodyId];
        ref BodySim bodySim = ref GetBodySim(body);
        mass = body.Mass;
        localCenter = ToVector2(bodySim.LocalCenter);
        rotationalInertia = body.Inertia + body.Mass * Dot(bodySim.LocalCenter, bodySim.LocalCenter);
    }
}
