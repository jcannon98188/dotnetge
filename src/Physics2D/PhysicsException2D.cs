using System;

namespace DotNetGE.Physics2D;

/// <summary>
/// A Component the 2D physics step cannot make sense of: a Body without a pose, a Collider attached to an Entity that is no Body, a polygon with fewer than three
/// points, a joint between Entities that are no Bodies. The message names the Entity and what to change.
/// </summary>
public sealed class PhysicsException2D : InvalidOperationException
{
    /// <summary>Creates the exception.</summary>
    public PhysicsException2D(string message)
        : base(message)
    {
    }
}
