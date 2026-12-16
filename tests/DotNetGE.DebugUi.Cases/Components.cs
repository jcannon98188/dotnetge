using DotNetGE.Ecs;

namespace DotNetGE.DebugUi.Cases;

/// <summary>A component of two integers.</summary>
[Component]
public partial struct Pos
{
    public int X;
    public int Y;
}

/// <summary>A component of one float.</summary>
[Component]
public partial struct Vel
{
    public float Dx;
}

/// <summary>A component of a handle to another Entity, a handle to a text and a flag.</summary>
[Component]
public partial struct Link
{
    public Entity Target;
    public TextHandle Label;
    public bool Flag;
}

/// <summary>A component with no data.</summary>
[Component]
public partial struct Mark
{
}
