// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of contact.c: the manifold function registers, contact creation and destruction and the contact update.

using System;
using DotNetGE.Physics;
using static DotNetGE.Physics2D.MathFunctions;

namespace DotNetGE.Physics2D;

internal sealed partial class PhysicsWorld2D
{
    // Register of the manifold functions by (shape type A, shape type B): 0 none, 1 primary, 2 secondary (swap the shapes).
    private static readonly byte[] s_registers = new byte[25];

    private static void AddType(ShapeType type1, ShapeType type2)
    {
        s_registers[((int)type1 * 5) + (int)type2] = 1;
        if (type1 != type2)
        {
            s_registers[((int)type2 * 5) + (int)type1] = 2;
        }
    }

    private static void InitializeContactRegisters()
    {
        AddType(ShapeType.Circle, ShapeType.Circle);
        AddType(ShapeType.Capsule, ShapeType.Circle);
        AddType(ShapeType.Capsule, ShapeType.Capsule);
        AddType(ShapeType.Polygon, ShapeType.Circle);
        AddType(ShapeType.Polygon, ShapeType.Capsule);
        AddType(ShapeType.Polygon, ShapeType.Polygon);
        AddType(ShapeType.Segment, ShapeType.Circle);
        AddType(ShapeType.Segment, ShapeType.Capsule);
        AddType(ShapeType.Segment, ShapeType.Polygon);
        AddType(ShapeType.ChainSegment, ShapeType.Circle);
        AddType(ShapeType.ChainSegment, ShapeType.Capsule);
        AddType(ShapeType.ChainSegment, ShapeType.Polygon);
    }

    private static Manifold CollideShapes(in Shape shapeA, Xform xfA, in Shape shapeB, Xform xfB, ref SimplexCache cache)
    {
        switch ((int)shapeA.Type * 5 + (int)shapeB.Type)
        {
            case (int)ShapeType.Circle * 5 + (int)ShapeType.Circle:
                return ManifoldFunctions.CollideCircles(in shapeA.Circle, xfA, in shapeB.Circle, xfB);
            case (int)ShapeType.Capsule * 5 + (int)ShapeType.Circle:
                return ManifoldFunctions.CollideCapsuleAndCircle(in shapeA.Capsule, xfA, in shapeB.Circle, xfB);
            case (int)ShapeType.Capsule * 5 + (int)ShapeType.Capsule:
                return ManifoldFunctions.CollideCapsules(in shapeA.Capsule, xfA, in shapeB.Capsule, xfB);
            case (int)ShapeType.Polygon * 5 + (int)ShapeType.Circle:
                return ManifoldFunctions.CollidePolygonAndCircle(in shapeA.Polygon, xfA, in shapeB.Circle, xfB);
            case (int)ShapeType.Polygon * 5 + (int)ShapeType.Capsule:
                return ManifoldFunctions.CollidePolygonAndCapsule(in shapeA.Polygon, xfA, in shapeB.Capsule, xfB);
            case (int)ShapeType.Polygon * 5 + (int)ShapeType.Polygon:
                return ManifoldFunctions.CollidePolygons(in shapeA.Polygon, xfA, in shapeB.Polygon, xfB);
            case (int)ShapeType.Segment * 5 + (int)ShapeType.Circle:
                return ManifoldFunctions.CollideSegmentAndCircle(in shapeA.Segment, xfA, in shapeB.Circle, xfB);
            case (int)ShapeType.Segment * 5 + (int)ShapeType.Capsule:
                return ManifoldFunctions.CollideSegmentAndCapsule(in shapeA.Segment, xfA, in shapeB.Capsule, xfB);
            case (int)ShapeType.Segment * 5 + (int)ShapeType.Polygon:
                return ManifoldFunctions.CollideSegmentAndPolygon(in shapeA.Segment, xfA, in shapeB.Polygon, xfB);
            case (int)ShapeType.ChainSegment * 5 + (int)ShapeType.Circle:
                return ManifoldFunctions.CollideChainSegmentAndCircle(in shapeA.ChainSegment, xfA, in shapeB.Circle, xfB);
            case (int)ShapeType.ChainSegment * 5 + (int)ShapeType.Capsule:
                return ManifoldFunctions.CollideChainSegmentAndCapsule(in shapeA.ChainSegment, xfA, in shapeB.Capsule, xfB, ref cache);
            case (int)ShapeType.ChainSegment * 5 + (int)ShapeType.Polygon:
                return ManifoldFunctions.CollideChainSegmentAndPolygon(in shapeA.ChainSegment, xfA, in shapeB.Polygon, xfB, ref cache);
            default:
                return default;
        }
    }

    private static float MixFriction(float friction1, float friction2) => MathF.Sqrt(friction1 * friction2);

    private static float MixRestitution(float restitution1, float restitution2) => restitution1 > restitution2 ? restitution1 : restitution2;

    // Events of the step. The end event arrays are double buffered by _endEventArrayIndex.
    private readonly StructList<ShapeEvent2D> _contactBeginEvents = new(16);
    private readonly StructList<ShapeEvent2D>[] _contactEndEvents = { new(16), new(16) };
    private readonly StructList<ShapeEvent2D> _sensorBeginEvents = new(16);
    private readonly StructList<ShapeEvent2D>[] _sensorEndEvents = { new(16), new(16) };

    private static ShapeEvent2D MakeEvent(ContactEventKind kind, in Shape shapeA, in Shape shapeB)
    {
        ShapeEvent2D e;
        e.Kind = kind;
        e.ShapeA = shapeA.Id;
        e.ShapeB = shapeB.Id;
        e.UserDataA = shapeA.UserData;
        e.UserDataB = shapeB.UserData;
        return e;
    }

    /// <summary>b2CreateContact.</summary>
    private void CreateContact(int shapeIdA, int shapeIdB)
    {
        ShapeType type1 = _shapes.Data[shapeIdA].Type;
        ShapeType type2 = _shapes.Data[shapeIdB].Type;

        byte reg = s_registers[((int)type1 * 5) + (int)type2];
        if (reg == 0)
        {
            // For example, no segment vs segment collision
            return;
        }

        if (reg == 2)
        {
            // flip order
            CreateContact(shapeIdB, shapeIdA);
            return;
        }

        ref Shape shapeA = ref _shapes.Data[shapeIdA];
        ref Shape shapeB = ref _shapes.Data[shapeIdB];

        ref Body bodyA = ref _bodies.Data[shapeA.BodyId];
        ref Body bodyB = ref _bodies.Data[shapeB.BodyId];

        int setIndex;
        if (bodyA.SetIndex == SetType.Awake || bodyB.SetIndex == SetType.Awake)
        {
            setIndex = SetType.Awake;
        }
        else
        {
            // sleeping and non-touching contacts live in the disabled set
            // later if this set is found to be touching then the sleeping
            // islands will be linked and the contact moved to the merged island
            setIndex = SetType.Disabled;
        }

        SolverSet set = _solverSets[setIndex];

        // Create contact key and contact
        int contactId = _contactIdPool.Alloc();
        if (contactId == _contactList.Count)
        {
            _contactList.Push(default);
        }

        ref Contact contact = ref _contactList.Data[contactId];
        contact.ContactId = contactId;
        contact.SetIndex = setIndex;
        contact.ColorIndex = Constants.NullIndex;
        contact.LocalIndex = set.ContactSims.Count;
        contact.IslandId = Constants.NullIndex;
        contact.IslandPrev = Constants.NullIndex;
        contact.IslandNext = Constants.NullIndex;
        contact.ShapeIdA = shapeIdA;
        contact.ShapeIdB = shapeIdB;
        contact.IsMarked = false;
        contact.Flags = 0;

        if (shapeA.EnableContactEvents || shapeB.EnableContactEvents)
        {
            contact.Flags |= ContactFlags.EnableContactEvents;
        }

        // Connect to body A
        {
            contact.Edge0.BodyId = shapeA.BodyId;
            contact.Edge0.PrevKey = Constants.NullIndex;
            contact.Edge0.NextKey = bodyA.HeadContactKey;

            int keyA = (contactId << 1) | 0;
            int headContactKey = bodyA.HeadContactKey;
            if (headContactKey != Constants.NullIndex)
            {
                ref Contact headContact = ref _contactList.Data[headContactKey >> 1];
                headContact.Edge(headContactKey & 1).PrevKey = keyA;
            }

            bodyA.HeadContactKey = keyA;
            bodyA.ContactCount += 1;
        }

        // Connect to body B
        {
            contact.Edge1.BodyId = shapeB.BodyId;
            contact.Edge1.PrevKey = Constants.NullIndex;
            contact.Edge1.NextKey = bodyB.HeadContactKey;

            int keyB = (contactId << 1) | 1;
            int headContactKey = bodyB.HeadContactKey;
            if (bodyB.HeadContactKey != Constants.NullIndex)
            {
                ref Contact headContact = ref _contactList.Data[headContactKey >> 1];
                headContact.Edge(headContactKey & 1).PrevKey = keyB;
            }

            bodyB.HeadContactKey = keyB;
            bodyB.ContactCount += 1;
        }

        // Add to pair set for fast lookup
        ulong pairKey = BroadPhase.ShapePairKey(shapeIdA, shapeIdB);
        _broadPhase.PairSet.Add(pairKey);

        // Contacts are created as non-touching. Later if they are found to be touching
        // they will link islands and be moved into the constraint graph.
        int simIndex = set.ContactSims.Add();
        ref ContactSim contactSim = ref set.ContactSims.Data[simIndex];
        contactSim.ContactId = contactId;
        contactSim.BodySimIndexA = Constants.NullIndex;
        contactSim.BodySimIndexB = Constants.NullIndex;
        contactSim.InvMassA = 0.0f;
        contactSim.InvIA = 0.0f;
        contactSim.InvMassB = 0.0f;
        contactSim.InvIB = 0.0f;
        contactSim.ShapeIdA = shapeIdA;
        contactSim.ShapeIdB = shapeIdB;
        contactSim.Cache = default;
        contactSim.Manifold = default;
        contactSim.Friction = MixFriction(shapeA.Friction, shapeB.Friction);
        contactSim.Restitution = MixRestitution(shapeA.Restitution, shapeB.Restitution);
        contactSim.TangentSpeed = 0.0f;
        contactSim.SimFlags = 0;

        if (shapeA.EnablePreSolveEvents || shapeB.EnablePreSolveEvents)
        {
            contactSim.SimFlags |= ContactSimFlags.EnablePreSolveEvents;
        }
    }

    /// <summary>
    /// b2DestroyContact. A contact is destroyed when:
    /// - broad-phase proxies stop overlapping
    /// - a body is destroyed
    /// - a body is disabled
    /// - a body changes type from dynamic to kinematic or static
    /// - a shape is destroyed
    /// - contact filtering is modified
    /// </summary>
    private void DestroyContact(ref Contact contact, bool wakeBodies)
    {
        // Remove pair from set
        ulong pairKey = BroadPhase.ShapePairKey(contact.ShapeIdA, contact.ShapeIdB);
        _broadPhase.PairSet.Remove(pairKey);

        int bodyIdA = contact.Edge0.BodyId;
        int bodyIdB = contact.Edge1.BodyId;
        ref Body bodyA = ref _bodies.Data[bodyIdA];
        ref Body bodyB = ref _bodies.Data[bodyIdB];

        uint flags = contact.Flags;
        bool touching = (flags & ContactFlags.Touching) != 0;

        // End touch event
        if (touching && (flags & ContactFlags.EnableContactEvents) != 0)
        {
            _contactEndEvents[_endEventArrayIndex].Push(MakeEvent(ContactEventKind.EndContact, in _shapes.Data[contact.ShapeIdA], in _shapes.Data[contact.ShapeIdB]));
        }

        // Remove from body A
        if (contact.Edge0.PrevKey != Constants.NullIndex)
        {
            ref Contact prevContact = ref _contactList.Data[contact.Edge0.PrevKey >> 1];
            prevContact.Edge(contact.Edge0.PrevKey & 1).NextKey = contact.Edge0.NextKey;
        }

        if (contact.Edge0.NextKey != Constants.NullIndex)
        {
            ref Contact nextContact = ref _contactList.Data[contact.Edge0.NextKey >> 1];
            nextContact.Edge(contact.Edge0.NextKey & 1).PrevKey = contact.Edge0.PrevKey;
        }

        int contactId = contact.ContactId;

        int edgeKeyA = (contactId << 1) | 0;
        if (bodyA.HeadContactKey == edgeKeyA)
        {
            bodyA.HeadContactKey = contact.Edge0.NextKey;
        }

        bodyA.ContactCount -= 1;

        // Remove from body B
        if (contact.Edge1.PrevKey != Constants.NullIndex)
        {
            ref Contact prevContact = ref _contactList.Data[contact.Edge1.PrevKey >> 1];
            prevContact.Edge(contact.Edge1.PrevKey & 1).NextKey = contact.Edge1.NextKey;
        }

        if (contact.Edge1.NextKey != Constants.NullIndex)
        {
            ref Contact nextContact = ref _contactList.Data[contact.Edge1.NextKey >> 1];
            nextContact.Edge(contact.Edge1.NextKey & 1).PrevKey = contact.Edge1.PrevKey;
        }

        int edgeKeyB = (contactId << 1) | 1;
        if (bodyB.HeadContactKey == edgeKeyB)
        {
            bodyB.HeadContactKey = contact.Edge1.NextKey;
        }

        bodyB.ContactCount -= 1;

        // Remove contact from the array that owns it
        if (contact.IslandId != Constants.NullIndex)
        {
            UnlinkContact(ref contact);
        }

        if (contact.ColorIndex != Constants.NullIndex)
        {
            // contact is an active constraint
            RemoveContactFromGraph(bodyIdA, bodyIdB, contact.ColorIndex, contact.LocalIndex);
        }
        else
        {
            // contact is non-touching or is sleeping or is a sensor
            SolverSet set = _solverSets[contact.SetIndex];
            int movedIndex = set.ContactSims.RemoveSwap(contact.LocalIndex);
            if (movedIndex != Constants.NullIndex)
            {
                int movedContactId = set.ContactSims.Data[contact.LocalIndex].ContactId;
                _contactList.Data[movedContactId].LocalIndex = contact.LocalIndex;
            }
        }

        contact.ContactId = Constants.NullIndex;
        contact.SetIndex = Constants.NullIndex;
        contact.ColorIndex = Constants.NullIndex;
        contact.LocalIndex = Constants.NullIndex;

        _contactIdPool.Free(contactId);

        if (wakeBodies && touching)
        {
            WakeBody(ref bodyA);
            WakeBody(ref bodyB);
        }
    }

    /// <summary>b2GetContactSim.</summary>
    private ref ContactSim GetContactSim(in Contact contact)
    {
        if (contact.SetIndex == SetType.Awake && contact.ColorIndex != Constants.NullIndex)
        {
            // contact lives in constraint graph
            return ref _colors[contact.ColorIndex].ContactSims.Data[contact.LocalIndex];
        }

        return ref _solverSets[contact.SetIndex].ContactSims.Data[contact.LocalIndex];
    }

    /// <summary>b2UpdateContact: recompute the manifold and carry the impulses over to matching points. Returns true when touching.</summary>
    private bool UpdateContact(ref ContactSim contactSim, ref Shape shapeA, Xform transformA, Vec2 centerOffsetA, ref Shape shapeB, Xform transformB, Vec2 centerOffsetB)
    {
        Manifold oldManifold = contactSim.Manifold;

        contactSim.Manifold = CollideShapes(in shapeA, transformA, in shapeB, transformB, ref contactSim.Cache);

        contactSim.Friction = MixFriction(shapeA.Friction, shapeB.Friction);
        contactSim.Restitution = MixRestitution(shapeA.Restitution, shapeB.Restitution);

        // todo branch improves perf?
        if (shapeA.RollingResistance > 0.0f || shapeB.RollingResistance > 0.0f)
        {
            float radiusA = shapeA.GetRadius();
            float radiusB = shapeB.GetRadius();
            float maxRadius = MaxFloat(radiusA, radiusB);
            contactSim.RollingResistance = MaxFloat(shapeA.RollingResistance, shapeB.RollingResistance) * maxRadius;
        }
        else
        {
            contactSim.RollingResistance = 0.0f;
        }

        contactSim.TangentSpeed = shapeA.TangentSpeed + shapeB.TangentSpeed;

        int pointCount = contactSim.Manifold.PointCount;
        bool touching = pointCount > 0;

        if (touching && (shapeA.EnableHitEvents || shapeB.EnableHitEvents))
        {
            contactSim.SimFlags |= ContactSimFlags.EnableHitEvent;
        }
        else
        {
            contactSim.SimFlags &= ~ContactSimFlags.EnableHitEvent;
        }

        if (pointCount > 0)
        {
            contactSim.Manifold.RollingImpulse = oldManifold.RollingImpulse;
        }

        // Match old contact ids to new contact ids and copy the
        // stored impulses to warm start the solver.
        for (int i = 0; i < pointCount; ++i)
        {
            ref ManifoldPoint mp2 = ref contactSim.Manifold.Points[i];

            // shift anchors to be center of mass relative
            mp2.AnchorA = Sub(mp2.AnchorA, centerOffsetA);
            mp2.AnchorB = Sub(mp2.AnchorB, centerOffsetB);

            mp2.NormalImpulse = 0.0f;
            mp2.TangentImpulse = 0.0f;
            mp2.TotalNormalImpulse = 0.0f;
            mp2.NormalVelocity = 0.0f;
            mp2.Persisted = false;

            ushort id2 = mp2.Id;

            for (int j = 0; j < oldManifold.PointCount; ++j)
            {
                ref ManifoldPoint mp1 = ref oldManifold.Points[j];

                if (mp1.Id == id2)
                {
                    mp2.NormalImpulse = mp1.NormalImpulse;
                    mp2.TangentImpulse = mp1.TangentImpulse;
                    mp2.Persisted = true;
                    mp1.NormalImpulse = 0.0f;
                    mp1.TangentImpulse = 0.0f;
                    break;
                }
            }
        }

        if (touching)
        {
            contactSim.SimFlags |= ContactSimFlags.Touching;
        }
        else
        {
            contactSim.SimFlags &= ~ContactSimFlags.Touching;
        }

        return touching;
    }
}
