// Derived from Box2D v3.1.1 (https://github.com/erincatto/box2d), Copyright (c) 2023 Erin Catto, MIT licence (see Box2D-LICENSE.txt).
// Port of constraint_graph.c: graph colouring of contacts and joints.

namespace DotNetGE.Physics2D;

internal sealed partial class PhysicsWorld2D
{
    /// <summary>b2AddContactToGraph: colour the contact and copy its sim into the colour's array.</summary>
    private void AddContactToGraph(ref ContactSim contactSim, ref Contact contact)
    {
        int colorIndex = OverflowIndex;

        int bodyIdA = contact.Edge0.BodyId;
        int bodyIdB = contact.Edge1.BodyId;
        ref Body bodyA = ref _bodies.Data[bodyIdA];
        ref Body bodyB = ref _bodies.Data[bodyIdB];
        bool staticA = bodyA.SetIndex == SetType.Static;
        bool staticB = bodyB.SetIndex == SetType.Static;

        if (staticA == false && staticB == false)
        {
            for (int i = 0; i < OverflowIndex; ++i)
            {
                GraphColor c = _colors[i];
                if (c.BodySet.GetBit(bodyIdA) || c.BodySet.GetBit(bodyIdB))
                {
                    continue;
                }

                c.BodySet.SetBitGrow(bodyIdA);
                c.BodySet.SetBitGrow(bodyIdB);
                colorIndex = i;
                break;
            }
        }
        else if (staticA == false)
        {
            // No static contacts in color 0
            for (int i = 1; i < OverflowIndex; ++i)
            {
                GraphColor c = _colors[i];
                if (c.BodySet.GetBit(bodyIdA))
                {
                    continue;
                }

                c.BodySet.SetBitGrow(bodyIdA);
                colorIndex = i;
                break;
            }
        }
        else if (staticB == false)
        {
            // No static contacts in color 0
            for (int i = 1; i < OverflowIndex; ++i)
            {
                GraphColor c = _colors[i];
                if (c.BodySet.GetBit(bodyIdB))
                {
                    continue;
                }

                c.BodySet.SetBitGrow(bodyIdB);
                colorIndex = i;
                break;
            }
        }

        GraphColor color = _colors[colorIndex];
        contact.ColorIndex = colorIndex;
        contact.LocalIndex = color.ContactSims.Count;

        int newIndex = color.ContactSims.Add();
        ref ContactSim newContact = ref color.ContactSims.Data[newIndex];
        newContact = contactSim;

        if (staticA)
        {
            newContact.BodySimIndexA = Constants.NullIndex;
            newContact.InvMassA = 0.0f;
            newContact.InvIA = 0.0f;
        }
        else
        {
            SolverSet awakeSet = _solverSets[SetType.Awake];
            int localIndex = bodyA.LocalIndex;
            newContact.BodySimIndexA = localIndex;

            ref BodySim bodySimA = ref awakeSet.BodySims.Data[localIndex];
            newContact.InvMassA = bodySimA.InvMass;
            newContact.InvIA = bodySimA.InvInertia;
        }

        if (staticB)
        {
            newContact.BodySimIndexB = Constants.NullIndex;
            newContact.InvMassB = 0.0f;
            newContact.InvIB = 0.0f;
        }
        else
        {
            SolverSet awakeSet = _solverSets[SetType.Awake];
            int localIndex = bodyB.LocalIndex;
            newContact.BodySimIndexB = localIndex;

            ref BodySim bodySimB = ref awakeSet.BodySims.Data[localIndex];
            newContact.InvMassB = bodySimB.InvMass;
            newContact.InvIB = bodySimB.InvInertia;
        }
    }

    /// <summary>b2RemoveContactFromGraph.</summary>
    private void RemoveContactFromGraph(int bodyIdA, int bodyIdB, int colorIndex, int localIndex)
    {
        GraphColor color = _colors[colorIndex];

        if (colorIndex != OverflowIndex)
        {
            // might clear a bit for a static body, but this has no effect
            color.BodySet.ClearBit(bodyIdA);
            color.BodySet.ClearBit(bodyIdB);
        }

        int movedIndex = color.ContactSims.RemoveSwap(localIndex);
        if (movedIndex != Constants.NullIndex)
        {
            // Fix index on swapped contact
            int movedId = color.ContactSims.Data[localIndex].ContactId;

            // Fix moved contact
            _contactList.Data[movedId].LocalIndex = localIndex;
        }
    }

    private int AssignJointColor(int bodyIdA, int bodyIdB, bool staticA, bool staticB)
    {
        if (staticA == false && staticB == false)
        {
            for (int i = 0; i < OverflowIndex; ++i)
            {
                GraphColor c = _colors[i];
                if (c.BodySet.GetBit(bodyIdA) || c.BodySet.GetBit(bodyIdB))
                {
                    continue;
                }

                c.BodySet.SetBitGrow(bodyIdA);
                c.BodySet.SetBitGrow(bodyIdB);
                return i;
            }
        }
        else if (staticA == false)
        {
            for (int i = 0; i < OverflowIndex; ++i)
            {
                GraphColor c = _colors[i];
                if (c.BodySet.GetBit(bodyIdA))
                {
                    continue;
                }

                c.BodySet.SetBitGrow(bodyIdA);
                return i;
            }
        }
        else if (staticB == false)
        {
            for (int i = 0; i < OverflowIndex; ++i)
            {
                GraphColor c = _colors[i];
                if (c.BodySet.GetBit(bodyIdB))
                {
                    continue;
                }

                c.BodySet.SetBitGrow(bodyIdB);
                return i;
            }
        }

        return OverflowIndex;
    }

    /// <summary>b2CreateJointInGraph: returns the index of the new (zeroed) joint sim in the colour chosen; the colour is stored in the joint.</summary>
    private int CreateJointInGraph(ref Joint joint)
    {
        int bodyIdA = joint.Edge0.BodyId;
        int bodyIdB = joint.Edge1.BodyId;
        ref Body bodyA = ref _bodies.Data[bodyIdA];
        ref Body bodyB = ref _bodies.Data[bodyIdB];
        bool staticA = bodyA.SetIndex == SetType.Static;
        bool staticB = bodyB.SetIndex == SetType.Static;

        int colorIndex = AssignJointColor(bodyIdA, bodyIdB, staticA, staticB);

        GraphColor color = _colors[colorIndex];
        int index = color.JointSims.Add();
        joint.ColorIndex = colorIndex;
        joint.LocalIndex = color.JointSims.Count - 1;
        return index;
    }

    /// <summary>b2AddJointToGraph.</summary>
    private void AddJointToGraph(ref JointSim jointSim, ref Joint joint)
    {
        int index = CreateJointInGraph(ref joint);
        _colors[joint.ColorIndex].JointSims.Data[index] = jointSim;
    }

    /// <summary>b2RemoveJointFromGraph.</summary>
    private void RemoveJointFromGraph(int bodyIdA, int bodyIdB, int colorIndex, int localIndex)
    {
        GraphColor color = _colors[colorIndex];

        if (colorIndex != OverflowIndex)
        {
            // May clear static bodies, no effect
            color.BodySet.ClearBit(bodyIdA);
            color.BodySet.ClearBit(bodyIdB);
        }

        int movedIndex = color.JointSims.RemoveSwap(localIndex);
        if (movedIndex != Constants.NullIndex)
        {
            // Fix moved joint
            int movedId = color.JointSims.Data[localIndex].JointId;
            _joints.Data[movedId].LocalIndex = localIndex;
        }
    }
}
