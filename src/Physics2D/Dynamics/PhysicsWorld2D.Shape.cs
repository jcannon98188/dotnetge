// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of shape.c and sensor.c (shape creation and destruction, shape geometry dispatch, sensor overlaps).

using System;
using DotNetGE.Physics;
using static DotNetGE.Physics2D.MathFunctions;

namespace DotNetGE.Physics2D;

/// <summary>The part of b2ShapeDef the world uses.</summary>
internal struct ShapeDef
{
    public float Density;
    public float Friction;
    public float Restitution;
    public float RollingResistance;
    public float TangentSpeed;
    public Filter Filter;
    public long UserData;
    public bool IsSensor;
    public bool EnableSensorEvents;
    public bool EnableContactEvents;
    public bool InvokeContactCreation;

    /// <summary>b2DefaultShapeDef with the Box2D defaults of this version.</summary>
    public static ShapeDef Default()
    {
        ShapeDef def = default;
        def.Friction = 0.6f;
        def.Density = 1.0f;
        def.Filter = new Filter { CategoryBits = Constants.DefaultCategoryBits, MaskBits = Constants.DefaultMaskBits, GroupIndex = 0 };
        def.EnableContactEvents = true;
        def.EnableSensorEvents = true;
        def.InvokeContactCreation = true;
        return def;
    }
}

/// <summary>b2ShapeExtent.</summary>
internal struct ShapeExtent
{
    public float MinExtent;
    public float MaxExtent;
}

internal sealed partial class PhysicsWorld2D
{
    /// <summary>b2UpdateShapeAABBs.</summary>
    private static void UpdateShapeAabbs(ref Shape shape, Xform transform, BodyType proxyType)
    {
        const float speculativeDistance = Constants.SpeculativeDistance;
        const float aabbMargin = Constants.AabbMargin;

        // Compute a bounding box with a speculative margin
        Aabb aabb = ComputeShapeAabb(in shape, transform);
        aabb.LowerBound.X -= speculativeDistance;
        aabb.LowerBound.Y -= speculativeDistance;
        aabb.UpperBound.X += speculativeDistance;
        aabb.UpperBound.Y += speculativeDistance;
        shape.Aabb = aabb;

        // Smaller margin for static nodes that move infrequently
        float margin = proxyType == BodyType.Static ? speculativeDistance : aabbMargin;
        Aabb fatAabb;
        fatAabb.LowerBound.X = aabb.LowerBound.X - margin;
        fatAabb.LowerBound.Y = aabb.LowerBound.Y - margin;
        fatAabb.UpperBound.X = aabb.UpperBound.X + margin;
        fatAabb.UpperBound.Y = aabb.UpperBound.Y + margin;
        shape.FatAabb = fatAabb;
    }

    /// <summary>b2CreateShapeInternal. <paramref name="geometry"/> carries the type and the geometry (only the member selected by its Type is read). Returns the shape id.</summary>
    private int CreateShapeInternal(ref Body body, Xform transform, in ShapeDef def, in Shape geometry)
    {
        int shapeId = _shapeIdPool.Alloc();
        if (shapeId == _shapes.Count)
        {
            _shapes.Add();
        }

        ref Shape shape = ref _shapes.Data[shapeId];

        switch (geometry.Type)
        {
            case ShapeType.Capsule:
                shape.Capsule = geometry.Capsule;
                break;
            case ShapeType.Circle:
                shape.Circle = geometry.Circle;
                break;
            case ShapeType.Polygon:
                shape.Polygon = geometry.Polygon;
                break;
            case ShapeType.Segment:
                shape.Segment = geometry.Segment;
                break;
            case ShapeType.ChainSegment:
                shape.ChainSegment = geometry.ChainSegment;
                break;
        }

        shape.Id = shapeId;
        shape.BodyId = body.Id;
        shape.Type = geometry.Type;
        shape.Density = def.Density;
        shape.Friction = def.Friction;
        shape.Restitution = def.Restitution;
        shape.RollingResistance = def.RollingResistance;
        shape.TangentSpeed = def.TangentSpeed;
        shape.Filter = def.Filter;
        shape.UserData = def.UserData;
        shape.EnlargedAabb = false;
        shape.EnableSensorEvents = def.EnableSensorEvents;
        shape.EnableContactEvents = def.EnableContactEvents;
        shape.EnableHitEvents = false;
        shape.EnablePreSolveEvents = false;
        shape.ProxyKey = Constants.NullIndex;
        shape.LocalCentroid = GetShapeCentroid(in shape);
        shape.Aabb = default;
        shape.FatAabb = default;
        shape.Generation += 1;

        if (body.SetIndex != SetType.Disabled)
        {
            BodyType proxyType = body.Type;
            CreateShapeProxy(ref shape, proxyType, transform, def.InvokeContactCreation || def.IsSensor);
        }

        // Add to shape doubly linked list
        if (body.HeadShapeId != Constants.NullIndex)
        {
            _shapes.Data[body.HeadShapeId].PrevShapeId = shapeId;
        }

        shape.PrevShapeId = Constants.NullIndex;
        shape.NextShapeId = body.HeadShapeId;
        body.HeadShapeId = shapeId;
        body.ShapeCount += 1;

        if (def.IsSensor)
        {
            shape.SensorIndex = _sensors.Count;
            var sensor = new Sensor { ShapeId = shapeId };
            _sensors.Add(sensor);
        }
        else
        {
            shape.SensorIndex = Constants.NullIndex;
        }

        return shapeId;
    }

    /// <summary>b2DestroyShapeInternal.</summary>
    private void DestroyShapeInternal(ref Shape shape, ref Body body, bool wakeBodies)
    {
        int shapeId = shape.Id;

        // Remove the shape from the body's doubly linked list.
        if (shape.PrevShapeId != Constants.NullIndex)
        {
            _shapes.Data[shape.PrevShapeId].NextShapeId = shape.NextShapeId;
        }

        if (shape.NextShapeId != Constants.NullIndex)
        {
            _shapes.Data[shape.NextShapeId].PrevShapeId = shape.PrevShapeId;
        }

        if (shapeId == body.HeadShapeId)
        {
            body.HeadShapeId = shape.NextShapeId;
        }

        body.ShapeCount -= 1;

        // Remove the broad-phase proxy.
        DestroyShapeProxy(ref shape);

        // Destroy any contacts associated with the shape.
        int contactKey = body.HeadContactKey;
        while (contactKey != Constants.NullIndex)
        {
            int contactId = contactKey >> 1;
            int edgeIndex = contactKey & 1;

            ref Contact contact = ref _contactList.Data[contactId];
            contactKey = contact.Edge(edgeIndex).NextKey;

            if (contact.ShapeIdA == shapeId || contact.ShapeIdB == shapeId)
            {
                DestroyContact(ref contact, wakeBodies);
            }
        }

        if (shape.SensorIndex != Constants.NullIndex)
        {
            DestroySensor(ref shape);
        }

        _shapeIdPool.Free(shapeId);
        shape.Id = Constants.NullIndex;
    }

    /// <summary>b2CreateShapeProxy.</summary>
    private void CreateShapeProxy(ref Shape shape, BodyType type, Xform transform, bool forcePairCreation)
    {
        // Create proxies in the broad-phase.
        UpdateShapeAabbs(ref shape, transform, type);

        // Create proxies in the broad-phase.
        shape.ProxyKey = _broadPhase.CreateProxy(type, shape.FatAabb, shape.Filter.CategoryBits, shape.Id, forcePairCreation);
    }

    /// <summary>b2DestroyShapeProxy.</summary>
    private void DestroyShapeProxy(ref Shape shape)
    {
        if (shape.ProxyKey != Constants.NullIndex)
        {
            _broadPhase.DestroyProxy(shape.ProxyKey);
            shape.ProxyKey = Constants.NullIndex;
        }
    }

    /// <summary>b2ComputeShapeAABB.</summary>
    private static Aabb ComputeShapeAabb(in Shape shape, Xform xf)
    {
        switch (shape.Type)
        {
            case ShapeType.Capsule:
                return GeometryFunctions.ComputeCapsuleAabb(in shape.Capsule, xf);
            case ShapeType.Circle:
                return GeometryFunctions.ComputeCircleAabb(in shape.Circle, xf);
            case ShapeType.Polygon:
                return GeometryFunctions.ComputePolygonAabb(in shape.Polygon, xf);
            case ShapeType.Segment:
                return GeometryFunctions.ComputeSegmentAabb(in shape.Segment, xf);
            case ShapeType.ChainSegment:
                return GeometryFunctions.ComputeSegmentAabb(in shape.ChainSegment.Segment, xf);
            default:
            {
                Aabb empty;
                empty.LowerBound = xf.P;
                empty.UpperBound = xf.P;
                return empty;
            }
        }
    }

    /// <summary>b2GetShapeCentroid.</summary>
    private static Vec2 GetShapeCentroid(in Shape shape)
    {
        switch (shape.Type)
        {
            case ShapeType.Capsule:
                return Lerp(shape.Capsule.Center1, shape.Capsule.Center2, 0.5f);
            case ShapeType.Circle:
                return shape.Circle.Center;
            case ShapeType.Polygon:
                return shape.Polygon.Centroid;
            case ShapeType.Segment:
                return Lerp(shape.Segment.Point1, shape.Segment.Point2, 0.5f);
            case ShapeType.ChainSegment:
                return Lerp(shape.ChainSegment.Segment.Point1, shape.ChainSegment.Segment.Point2, 0.5f);
            default:
                return default;
        }
    }

    /// <summary>b2ComputeShapeMass.</summary>
    private static MassData ComputeShapeMass(in Shape shape)
    {
        switch (shape.Type)
        {
            case ShapeType.Capsule:
                return GeometryFunctions.ComputeCapsuleMass(in shape.Capsule, shape.Density);
            case ShapeType.Circle:
                return GeometryFunctions.ComputeCircleMass(in shape.Circle, shape.Density);
            case ShapeType.Polygon:
                return GeometryFunctions.ComputePolygonMass(in shape.Polygon, shape.Density);
            default:
                return default;
        }
    }

    /// <summary>b2ComputeShapeExtent.</summary>
    private static ShapeExtent ComputeShapeExtent(in Shape shape, Vec2 localCenter)
    {
        ShapeExtent extent = default;

        switch (shape.Type)
        {
            case ShapeType.Capsule:
            {
                float radius = shape.Capsule.Radius;
                extent.MinExtent = radius;
                Vec2 c1 = Sub(shape.Capsule.Center1, localCenter);
                Vec2 c2 = Sub(shape.Capsule.Center2, localCenter);
                extent.MaxExtent = MathF.Sqrt(MaxFloat(LengthSquared(c1), LengthSquared(c2))) + radius;
            }

            break;

            case ShapeType.Circle:
            {
                float radius = shape.Circle.Radius;
                extent.MinExtent = radius;
                extent.MaxExtent = Length(Sub(shape.Circle.Center, localCenter)) + radius;
            }

            break;

            case ShapeType.Polygon:
            {
                float minExtent = Constants.Huge;
                float maxExtentSqr = 0.0f;
                int count = shape.Polygon.Count;
                for (int i = 0; i < count; ++i)
                {
                    Vec2 v = shape.Polygon.Vertices[i];
                    float planeOffset = Dot(shape.Polygon.Normals[i], Sub(v, shape.Polygon.Centroid));
                    minExtent = MinFloat(minExtent, planeOffset);

                    float distanceSqr = LengthSquared(Sub(v, localCenter));
                    maxExtentSqr = MaxFloat(maxExtentSqr, distanceSqr);
                }

                extent.MinExtent = minExtent + shape.Polygon.Radius;
                extent.MaxExtent = MathF.Sqrt(maxExtentSqr) + shape.Polygon.Radius;
            }

            break;

            case ShapeType.Segment:
            {
                extent.MinExtent = 0.0f;
                Vec2 c1 = Sub(shape.Segment.Point1, localCenter);
                Vec2 c2 = Sub(shape.Segment.Point2, localCenter);
                extent.MaxExtent = MathF.Sqrt(MaxFloat(LengthSquared(c1), LengthSquared(c2)));
            }

            break;

            case ShapeType.ChainSegment:
            {
                extent.MinExtent = 0.0f;
                Vec2 c1 = Sub(shape.ChainSegment.Segment.Point1, localCenter);
                Vec2 c2 = Sub(shape.ChainSegment.Segment.Point2, localCenter);
                extent.MaxExtent = MathF.Sqrt(MaxFloat(LengthSquared(c1), LengthSquared(c2)));
            }

            break;
        }

        return extent;
    }

    /// <summary>b2RayCastShape: the input is in world space; the output point and normal are too.</summary>
    private static CastOutput RayCastShape(in RayCastInput input, in Shape shape, Xform transform)
    {
        RayCastInput localInput = input;
        localInput.Origin = InvTransformPoint(transform, input.Origin);
        localInput.Translation = InvRotateVector(transform.Q, input.Translation);

        CastOutput output = default;
        switch (shape.Type)
        {
            case ShapeType.Capsule:
                output = GeometryFunctions.RayCastCapsule(in localInput, in shape.Capsule);
                break;
            case ShapeType.Circle:
                output = GeometryFunctions.RayCastCircle(in localInput, in shape.Circle);
                break;
            case ShapeType.Polygon:
                output = GeometryFunctions.RayCastPolygon(in localInput, in shape.Polygon);
                break;
            case ShapeType.Segment:
                output = GeometryFunctions.RayCastSegment(in localInput, in shape.Segment, false);
                break;
            case ShapeType.ChainSegment:
                output = GeometryFunctions.RayCastSegment(in localInput, in shape.ChainSegment.Segment, true);
                break;
            default:
                return output;
        }

        output.Point = TransformPoint(transform, output.Point);
        output.Normal = RotateVector(transform.Q, output.Normal);
        return output;
    }

    /// <summary>b2ShapeCastShape.</summary>
    private static CastOutput ShapeCastShape(in ShapeCastInput input, in Shape shape, Xform transform)
    {
        ShapeCastInput localInput = input;

        for (int i = 0; i < localInput.Proxy.Count; ++i)
        {
            localInput.Proxy.Points[i] = InvTransformPoint(transform, input.Proxy.Points[i]);
        }

        localInput.Translation = InvRotateVector(transform.Q, input.Translation);

        CastOutput output = default;
        switch (shape.Type)
        {
            case ShapeType.Capsule:
                output = GeometryFunctions.ShapeCastCapsule(in localInput, in shape.Capsule);
                break;
            case ShapeType.Circle:
                output = GeometryFunctions.ShapeCastCircle(in localInput, in shape.Circle);
                break;
            case ShapeType.Polygon:
                output = GeometryFunctions.ShapeCastPolygon(in localInput, in shape.Polygon);
                break;
            case ShapeType.Segment:
                output = GeometryFunctions.ShapeCastSegment(in localInput, in shape.Segment);
                break;
            case ShapeType.ChainSegment:
                output = GeometryFunctions.ShapeCastSegment(in localInput, in shape.ChainSegment.Segment);
                break;
            default:
                return output;
        }

        output.Point = TransformPoint(transform, output.Point);
        output.Normal = RotateVector(transform.Q, output.Normal);
        return output;
    }

    /// <summary>b2CollideMover (the shape part): the plane normal is rotated back to world space on a hit; the plane point stays local, as in Box2D.</summary>
    private static PlaneResult CollideMoverShape(in Shape shape, Xform transform, in Capsule mover)
    {
        Capsule localMover;
        localMover.Center1 = InvTransformPoint(transform, mover.Center1);
        localMover.Center2 = InvTransformPoint(transform, mover.Center2);
        localMover.Radius = mover.Radius;

        PlaneResult result = default;
        switch (shape.Type)
        {
            case ShapeType.Capsule:
                result = GeometryFunctions.CollideMoverAndCapsule(in shape.Capsule, in localMover);
                break;
            case ShapeType.Circle:
                result = GeometryFunctions.CollideMoverAndCircle(in shape.Circle, in localMover);
                break;
            case ShapeType.Polygon:
                result = GeometryFunctions.CollideMoverAndPolygon(in shape.Polygon, in localMover);
                break;
            case ShapeType.Segment:
                result = GeometryFunctions.CollideMoverAndSegment(in shape.Segment, in localMover);
                break;
            case ShapeType.ChainSegment:
                result = GeometryFunctions.CollideMoverAndSegment(in shape.ChainSegment.Segment, in localMover);
                break;
            default:
                return result;
        }

        if (result.Hit == false)
        {
            return result;
        }

        result.Plane.Normal = RotateVector(transform.Q, result.Plane.Normal);
        return result;
    }

    /// <summary>b2MakeShapeDistanceProxy.</summary>
    private static ShapeProxy MakeShapeDistanceProxy(in Shape shape)
    {
        switch (shape.Type)
        {
            case ShapeType.Capsule:
                return DistanceFunctions.MakeProxy2(shape.Capsule.Center1, shape.Capsule.Center2, shape.Capsule.Radius);
            case ShapeType.Circle:
                return DistanceFunctions.MakeProxy1(shape.Circle.Center, shape.Circle.Radius);
            case ShapeType.Polygon:
                return DistanceFunctions.MakeProxy(shape.Polygon.Vertices, shape.Polygon.Count, shape.Polygon.Radius);
            case ShapeType.Segment:
                return DistanceFunctions.MakeProxy2(shape.Segment.Point1, shape.Segment.Point2, 0.0f);
            case ShapeType.ChainSegment:
                return DistanceFunctions.MakeProxy2(shape.ChainSegment.Segment.Point1, shape.ChainSegment.Segment.Point2, 0.0f);
            default:
                return default;
        }
    }

    // ---- sensor.c ----

    private static readonly Comparison<ShapeRef> s_compareShapeRefs = CompareShapeRefs;

    /// <summary>b2CompareShapeRefs: by shape id, then by generation.</summary>
    private static int CompareShapeRefs(ShapeRef a, ShapeRef b)
    {
        if (a.ShapeId < b.ShapeId)
        {
            return -1;
        }

        if (a.ShapeId == b.ShapeId)
        {
            if (a.Generation < b.Generation)
            {
                return -1;
            }

            if (a.Generation == b.Generation)
            {
                return 0;
            }
        }

        return 1;
    }

    /// <summary>The callback of the sensor query (b2SensorQueryCallback).</summary>
    private struct SensorQuery : ITreeQueryCallback
    {
        public PhysicsWorld2D World;
        public Sensor Sensor;
        public int SensorShapeId;
        public Xform Transform;

        public bool Callback(int proxyId, ulong userData)
        {
            int shapeId = (int)userData;
            PhysicsWorld2D world = World;
            ref Shape sensorShape = ref world._shapes.Data[SensorShapeId];

            // Are sensor events enabled on the other shape?
            if (shapeId == SensorShapeId)
            {
                return true;
            }

            ref Shape otherShape = ref world._shapes.Data[shapeId];

            // Are sensor events enabled on the other shape?
            if (otherShape.EnableSensorEvents == false)
            {
                return true;
            }

            // Skip shapes on the same body
            if (otherShape.BodyId == sensorShape.BodyId)
            {
                return true;
            }

            // Check filter
            if (Filter.ShouldShapesCollide(in sensorShape.Filter, in otherShape.Filter) == false)
            {
                return true;
            }

            Xform otherTransform = world.GetBodyTransform(otherShape.BodyId);

            DistanceInput input;
            input.ProxyA = MakeShapeDistanceProxy(in sensorShape);
            input.ProxyB = MakeShapeDistanceProxy(in otherShape);
            input.TransformA = Transform;
            input.TransformB = otherTransform;
            input.UseRadii = true;
            SimplexCache cache = default;
            DistanceOutput output = DistanceFunctions.ShapeDistance(in input, ref cache);

            bool overlaps = output.Distance < 10.0f * Constants.FltEpsilon;
            if (overlaps == false)
            {
                return true;
            }

            // Record the overlap
            int overlapIndex = Sensor.Overlaps2.Add();
            ref ShapeRef shapeRef = ref Sensor.Overlaps2.Data[overlapIndex];
            shapeRef.ShapeId = shapeId;
            shapeRef.Generation = otherShape.Generation;
            shapeRef.UserData = otherShape.UserData;
            return true;
        }
    }

    /// <summary>b2GetBodyTransform.</summary>
    private Xform GetBodyTransform(int bodyId)
    {
        ref Body body = ref _bodies.Data[bodyId];
        return GetBodyTransformQuick(in body);
    }

    private void PushSensorEvent(StructList<ShapeEvent2D> list, ContactEventKind kind, in Shape sensorShape, int visitorId, long visitorUserData)
    {
        ShapeEvent2D e;
        e.Kind = kind;
        e.ShapeA = sensorShape.Id;
        e.ShapeB = visitorId;
        e.UserDataA = sensorShape.UserData;
        e.UserDataB = visitorUserData;
        list.Push(e);
    }

    /// <summary>b2OverlapSensors, single threaded: finds the overlaps of every sensor and emits begin and end events by comparing with the last step.</summary>
    private void OverlapSensors()
    {
        int sensorCount = _sensors.Count;
        if (sensorCount == 0)
        {
            return;
        }

        if (_sensorEventBits.Length < sensorCount)
        {
            _sensorEventBits = new bool[sensorCount * 2];
        }

        for (int sensorIndex = 0; sensorIndex < sensorCount; ++sensorIndex)
        {
            _sensorEventBits[sensorIndex] = false;
            Sensor sensor = _sensors[sensorIndex];
            ref Shape sensorShape = ref _shapes.Data[sensor.ShapeId];

            // Swap overlap arrays
            StructList<ShapeRef> temp = sensor.Overlaps1;
            sensor.Overlaps1 = sensor.Overlaps2;
            sensor.Overlaps2 = temp;
            sensor.Overlaps2.Clear();

            // Append sensor overlaps
            ref Body body = ref _bodies.Data[sensorShape.BodyId];
            if (body.SetIndex == SetType.Disabled || sensorShape.EnableSensorEvents == false)
            {
                if (sensor.Overlaps1.Count != 0)
                {
                    // This sensor is dropping all overlaps because it has been disabled.
                    _sensorEventBits[sensorIndex] = true;
                }

                continue;
            }

            Xform transform = GetBodyTransformQuick(in body);

            var queryContext = new SensorQuery
            {
                World = this,
                Sensor = sensor,
                SensorShapeId = sensor.ShapeId,
                Transform = transform,
            };

            Aabb queryBounds = sensorShape.Aabb;

            // Query all trees
            _broadPhase.Trees[0].Query(queryBounds, sensorShape.Filter.MaskBits, ref queryContext);
            _broadPhase.Trees[1].Query(queryBounds, sensorShape.Filter.MaskBits, ref queryContext);
            _broadPhase.Trees[2].Query(queryBounds, sensorShape.Filter.MaskBits, ref queryContext);

            // Sort the overlaps by shape id and generation so the begin and end events can be found by a merge.
            if (sensor.Overlaps2.Count > 1)
            {
                new Span<ShapeRef>(sensor.Overlaps2.Data, 0, sensor.Overlaps2.Count).Sort(s_compareShapeRefs);
            }

            int count1 = sensor.Overlaps1.Count;
            int count2 = sensor.Overlaps2.Count;
            if (count1 != count2)
            {
                // something changed
                _sensorEventBits[sensorIndex] = true;
            }
            else
            {
                for (int i = 0; i < count1; ++i)
                {
                    ref ShapeRef s1 = ref sensor.Overlaps1.Data[i];
                    ref ShapeRef s2 = ref sensor.Overlaps2.Data[i];

                    if (s1.ShapeId != s2.ShapeId || s1.Generation != s2.Generation)
                    {
                        // something changed
                        _sensorEventBits[sensorIndex] = true;
                        break;
                    }
                }
            }
        }

        StructList<ShapeEvent2D> endEvents = _sensorEndEvents[_endEventArrayIndex];

        // Iterate sensors in order of their index (ascending, as the bit set walk of Box2D does).
        for (int sensorIndex = 0; sensorIndex < sensorCount; ++sensorIndex)
        {
            if (_sensorEventBits[sensorIndex] == false)
            {
                continue;
            }

            Sensor sensor = _sensors[sensorIndex];
            ref Shape sensorShape = ref _shapes.Data[sensor.ShapeId];

            int count1 = sensor.Overlaps1.Count;
            int count2 = sensor.Overlaps2.Count;
            ShapeRef[] refs1 = sensor.Overlaps1.Data;
            ShapeRef[] refs2 = sensor.Overlaps2.Data;

            // overlaps1 can have overlaps that end
            // overlaps2 can have overlaps that begin
            int index1 = 0, index2 = 0;
            while (index1 < count1 && index2 < count2)
            {
                ref ShapeRef r1 = ref refs1[index1];
                ref ShapeRef r2 = ref refs2[index2];
                if (r1.ShapeId == r2.ShapeId)
                {
                    if (r1.Generation < r2.Generation)
                    {
                        // end
                        PushSensorEvent(endEvents, ContactEventKind.SensorExit, in sensorShape, r1.ShapeId, r1.UserData);
                        index1 += 1;
                    }
                    else if (r1.Generation > r2.Generation)
                    {
                        // begin
                        PushSensorEvent(_sensorBeginEvents, ContactEventKind.SensorEnter, in sensorShape, r2.ShapeId, r2.UserData);
                        index2 += 1;
                    }
                    else
                    {
                        // persisted
                        index1 += 1;
                        index2 += 1;
                    }
                }
                else if (r1.ShapeId < r2.ShapeId)
                {
                    // end
                    PushSensorEvent(endEvents, ContactEventKind.SensorExit, in sensorShape, r1.ShapeId, r1.UserData);
                    index1 += 1;
                }
                else
                {
                    // begin
                    PushSensorEvent(_sensorBeginEvents, ContactEventKind.SensorEnter, in sensorShape, r2.ShapeId, r2.UserData);
                    index2 += 1;
                }
            }

            while (index1 < count1)
            {
                // end
                ref ShapeRef r1 = ref refs1[index1];
                PushSensorEvent(endEvents, ContactEventKind.SensorExit, in sensorShape, r1.ShapeId, r1.UserData);
                index1 += 1;
            }

            while (index2 < count2)
            {
                // begin
                ref ShapeRef r2 = ref refs2[index2];
                PushSensorEvent(_sensorBeginEvents, ContactEventKind.SensorEnter, in sensorShape, r2.ShapeId, r2.UserData);
                index2 += 1;
            }
        }
    }

    private bool[] _sensorEventBits = new bool[16];

    /// <summary>b2DestroySensor: emits end events for the current overlaps and removes the sensor (swap remove).</summary>
    private void DestroySensor(ref Shape sensorShape)
    {
        Sensor sensor = _sensors[sensorShape.SensorIndex];
        StructList<ShapeEvent2D> endEvents = _sensorEndEvents[_endEventArrayIndex];
        for (int i = 0; i < sensor.Overlaps2.Count; ++i)
        {
            ref ShapeRef r = ref sensor.Overlaps2.Data[i];
            PushSensorEvent(endEvents, ContactEventKind.SensorExit, in sensorShape, r.ShapeId, r.UserData);
        }

        int index = sensorShape.SensorIndex;
        int lastIndex = _sensors.Count - 1;
        if (index != lastIndex)
        {
            Sensor moved = _sensors[lastIndex];
            _sensors[index] = moved;
            _shapes.Data[moved.ShapeId].SensorIndex = index;
        }

        _sensors.RemoveAt(lastIndex);
        sensorShape.SensorIndex = Constants.NullIndex;
    }
}
