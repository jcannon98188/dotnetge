namespace DotNetGE.Physics;

/// <summary>
/// Which Colliders may touch which (ADR 0019). A Collider is in the categories its bits name and collides with the categories its mask names;
/// two Colliders collide when each one's categories meet the other's mask. A non-zero group overrides that: Colliders that share a positive group
/// always collide and Colliders that share a negative group never do. The rule is the one Box2D v3 uses.
/// </summary>
public readonly struct CollisionFilter
{
    /// <summary>Everything is in category 1 and collides with everything.</summary>
    public static CollisionFilter Default => new(1UL, ulong.MaxValue, 0);

    /// <summary>Creates a filter.</summary>
    /// <param name="categories">The bits of the categories this Collider is in.</param>
    /// <param name="mask">The bits of the categories this Collider collides with.</param>
    /// <param name="group">0 for no group, a positive number for a group that always collides, a negative one for a group that never does.</param>
    public CollisionFilter(ulong categories, ulong mask, int group = 0)
    {
        Categories = categories;
        Mask = mask;
        Group = group;
    }

    /// <summary>The bits of the categories this Collider is in.</summary>
    public ulong Categories { get; }

    /// <summary>The bits of the categories this Collider collides with.</summary>
    public ulong Mask { get; }

    /// <summary>The group index; see <see cref="CollisionFilter(ulong, ulong, int)"/>.</summary>
    public int Group { get; }

    /// <summary>True when Colliders with this filter and <paramref name="other"/> may collide. The test is symmetric.</summary>
    public bool ShouldCollide(CollisionFilter other)
    {
        if (Group == other.Group && Group != 0)
        {
            return Group > 0;
        }

        return (Mask & other.Categories) != 0 && (Categories & other.Mask) != 0;
    }
}
