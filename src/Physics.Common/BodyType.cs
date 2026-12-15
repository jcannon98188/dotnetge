namespace DotNetGE.Physics;

/// <summary>How a Body moves (ADR 0019).</summary>
public enum BodyType : byte
{
    /// <summary>Never moves and has no velocity.</summary>
    Static = 0,

    /// <summary>Moved by game code through its velocity, and pushes dynamic Bodies, but is not pushed by them.</summary>
    Kinematic = 1,

    /// <summary>Moved by the simulation: forces, gravity and contacts.</summary>
    Dynamic = 2,
}
