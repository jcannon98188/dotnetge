using System;

namespace DotNetGE.Physics3D;

/// <summary>
/// A Component the 3D physics step cannot make sense of: a Body without a pose, a Collider attached to an Entity that is no Body, a box with no size, a hull handle
/// nobody registered, a joint between Entities that are no Bodies. The message names the Entity and what to change.
/// </summary>
public sealed class PhysicsException3D : InvalidOperationException
{
    /// <summary>Creates the exception.</summary>
    public PhysicsException3D(string message)
        : base(message)
    {
    }
}
