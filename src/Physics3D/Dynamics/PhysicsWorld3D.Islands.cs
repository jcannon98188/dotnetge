using System.Collections.Generic;
using DotNetGE.Physics;

namespace DotNetGE.Physics3D;

/// <summary>A group of dynamic bodies that touch or are joined to each other, with the constraints between them: solved on its own, put to sleep as a whole.</summary>
internal sealed class Island
{
    public readonly List<RigidBody> Bodies = [];
    public readonly List<ContactConstraint> Contacts = [];
    public readonly List<JointConstraint> Joints = [];
    public bool CanSleep;

    /// <summary>Empties the island so the object can serve the next step.</summary>
    public void Clear()
    {
        Bodies.Clear();
        Contacts.Clear();
        Joints.Clear();
        CanSleep = false;
    }

    public void Setup(PhysicsWorld3D world, float dt)
    {
        foreach (var c in Contacts)
        {
            c.Setup(dt, world.Gravity, world.Settings);
        }

        foreach (var j in Joints)
        {
            j.Setup(dt, world.Settings);
        }

        foreach (var j in Joints)
        {
            j.WarmStart();
        }

        foreach (var c in Contacts)
        {
            c.WarmStart(world.Settings.WarmStartRatio);
        }
    }

    public void SolveVelocity(PhysicsWorld3D world)
    {
        for (var i = 0; i < world.Settings.VelocitySteps; i++)
        {
            foreach (var j in Joints)
            {
                j.SolveVelocity(world.Settings.VelocitySteps);
            }

            foreach (var c in Contacts)
            {
                c.SolveVelocity();
            }
        }
    }

    public void SolvePosition(PhysicsWorld3D world)
    {
        for (var i = 0; i < world.Settings.PositionSteps; i++)
        {
            foreach (var j in Joints)
            {
                j.SolvePosition(world.Settings);
            }

            foreach (var c in Contacts)
            {
                c.SolvePosition(world.Settings);
            }
        }
    }
}

internal sealed partial class PhysicsWorld3D
{
    private readonly List<Island> _islands = [];
    private readonly List<Island> _islandPool = [];
    private readonly Dictionary<int, int> _islandOfRoot = [];
    private int[] _parent = [];

    private int Find(int i)
    {
        while (_parent[i] != i)
        {
            _parent[i] = _parent[_parent[i]];
            i = _parent[i];
        }

        return i;
    }

    private void Union(int a, int b)
    {
        var ra = Find(a);
        var rb = Find(b);
        if (ra == rb)
        {
            return;
        }

        // The lower root wins, so the island is named by its lowest body.
        if (ra < rb)
        {
            _parent[rb] = ra;
        }
        else
        {
            _parent[ra] = rb;
        }
    }

    private void BuildIslands()
    {
        // A joint wakes the sleeping body it holds on to.
        bool again;
        do
        {
            again = false;
            foreach (var j in _joints)
            {
                var a = j.BodyA;
                var b = j.BodyB;
                if (a.IsDynamic && b.IsDynamic && a.IsAwake != b.IsAwake)
                {
                    Wake(a);
                    Wake(b);
                    again = true;
                }
                else if (Active(a) && b.IsDynamic && !b.IsAwake)
                {
                    Wake(b);
                    again = true;
                }
                else if (Active(b) && a.IsDynamic && !a.IsAwake)
                {
                    Wake(a);
                    again = true;
                }
            }
        }
        while (again);

        if (_parent.Length < _bodies.Count)
        {
            _parent = new int[_bodies.Count * 2];
        }

        for (var i = 0; i < _bodies.Count; i++)
        {
            _parent[i] = i;
            _bodies[i].Island = -1;
        }

        foreach (var c in _constraints)
        {
            if (c.BodyA.IsDynamic && c.BodyB.IsDynamic)
            {
                Union(c.BodyA.Id, c.BodyB.Id);
            }
        }

        foreach (var j in _joints)
        {
            if (j.BodyA.IsDynamic && j.BodyB.IsDynamic)
            {
                Union(j.BodyA.Id, j.BodyB.Id);
            }
        }

        _islands.Clear();
        var islandOfRoot = _islandOfRoot;
        islandOfRoot.Clear();
        foreach (var b in _bodies)
        {
            if (!b.IsDynamic || !b.IsAwake)
            {
                continue;
            }

            var root = Find(b.Id);
            if (!islandOfRoot.TryGetValue(root, out var index))
            {
                index = _islands.Count;
                islandOfRoot[root] = index;
                if (index < _islandPool.Count)
                {
                    _islandPool[index].Clear();
                }
                else
                {
                    _islandPool.Add(new Island());
                }

                _islands.Add(_islandPool[index]);
            }

            b.Island = index;
            _islands[index].Bodies.Add(b);
        }

        foreach (var c in _constraints)
        {
            var owner = c.BodyA.IsDynamic ? c.BodyA : (c.BodyB.IsDynamic ? c.BodyB : null);
            if (owner != null && owner.Island >= 0)
            {
                _islands[owner.Island].Contacts.Add(c);
            }
        }

        foreach (var j in _joints)
        {
            var owner = j.BodyA.IsDynamic ? j.BodyA : (j.BodyB.IsDynamic ? j.BodyB : null);
            if (owner != null && owner.Island >= 0)
            {
                _islands[owner.Island].Joints.Add(j);
            }
        }
    }

}

/// <summary>A constraint between two bodies other than a contact.</summary>
internal abstract class JointConstraint
{
    protected JointConstraint(RigidBody a, RigidBody b)
    {
        BodyA = a;
        BodyB = b;
    }

    public RigidBody BodyA { get; }

    public RigidBody BodyB { get; }

    /// <summary>False keeps the two bodies from colliding with each other, as Box2D does by default.</summary>
    public bool CollideConnected { get; set; } = true;

    public abstract void Setup(float dt, SolverSettings settings);

    public abstract void WarmStart();

    public abstract void SolveVelocity(int iterations);

    public abstract bool SolvePosition(SolverSettings settings);
}
