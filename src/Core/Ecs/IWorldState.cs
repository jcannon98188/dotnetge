namespace DotNetGE.Ecs;

/// <summary>
/// Engine state that belongs to one World but is held by an object, not in bytes the World owns (ADR 0034): the Input Service's Action State. The World asks it
/// to save itself into every Snapshot, so it is in the World hash and in a Recording's checkpoints, and hands it its bytes when the World is restored. It is
/// the way a managed Resource gets into a Snapshot; a game's own Resources are unmanaged structs and need none of this.
/// </summary>
internal interface IWorldState
{
    /// <summary>Writes every value that decides what the state will answer next, in an order that does not depend on how the state came to be.</summary>
    void Save(ByteWriter writer);

    /// <summary>Replaces the state with what <see cref="Save"/> wrote.</summary>
    /// <exception cref="System.IO.InvalidDataException">The bytes are damaged or are of a state with another shape.</exception>
    void Load(ByteReader reader);
}
