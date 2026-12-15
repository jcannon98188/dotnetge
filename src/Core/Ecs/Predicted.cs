namespace DotNetGE.Ecs;

/// <summary>
/// The Tag of Entities whose state a Client predicts and may rewind (ADR 0013, ADR 0005). While a Prediction Set is re-run, every write Query is
/// narrowed to Entities that have it; the Rewind Ring records only these Entities. It is declared by hand because Core does not run its own
/// generator; its stable id is the generator's hash of the name.
/// </summary>
public readonly struct Predicted : IComponent
{
    /// <summary>The descriptor of <see cref="Predicted"/>.</summary>
    public static ComponentDescriptor Descriptor { get; } = new(0x7E57AECAFB0B08EEUL, "DotNetGE.Ecs.Predicted", 0, true);
}
