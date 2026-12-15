using DotNetGE.Assets;
using DotNetGE.Ecs;

namespace DotNetGE.Scenes.Cases;

/// <summary>An enum field: a Scene gives it as its number.</summary>
public enum Mode : byte
{
    Idle = 0,
    Alert = 2,
}

/// <summary>A plain struct inside a Component: a Scene sets its fields as <c>Range.Min</c> or as a nested object.</summary>
public struct Pair
{
    public int Min;
    public int Max;
}

[Component]
public partial struct Spot
{
    public int X;
    public int Y;
}

[Component]
public partial struct Light
{
    public float Intensity;
    public Mode Mode;
    public Pair Range;
}

/// <summary>An Entity field: a Scene names the Entity by its local name.</summary>
[Component]
public partial struct Follows
{
    public Entity Target;
}

/// <summary>A text field and an Asset Reference field.</summary>
[Component]
public partial struct Label
{
    public TextHandle Title;
    public AssetRef<object> Icon;
}

[Component]
public partial struct Marker
{
}

/// <summary>A replicated Component: a Server gives an Entity with it a Network Id when the Scene spawns.</summary>
[Component]
[Replicated]
public partial struct Networked
{
    public int Team;
}
