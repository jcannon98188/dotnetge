using DotNetGE.Ecs;

namespace DotNetGE.Net.Cases;

/// <summary>A replicated Component of plain numbers.</summary>
[Component]
[Replicated]
public partial struct Position
{
    public float X;
    public float Y;
}

/// <summary>A replicated Component of one integer: the cheapest thing to change on its own.</summary>
[Component]
[Replicated]
public partial struct Health
{
    public int Value;
}

/// <summary>A replicated Entity reference: it travels as a Network Id and is mapped back on every side (ADR 0005).</summary>
[Component]
[Replicated]
public partial struct Follows
{
    public Entity Target;
}

/// <summary>A replicated text field: it travels by value, because a Text Handle belongs to one World's Text Store.</summary>
[Component]
[Replicated]
public partial struct Name
{
    public TextHandle Value;
}

/// <summary>A replicated tag: it has no data, only its presence.</summary>
[Component]
[Replicated]
public partial struct Visible
{
}

/// <summary>A Component that is not replicated: each side keeps its own.</summary>
[Component]
public partial struct Private
{
    public int Secret;
}

/// <summary>A message with an Entity field, which is mapped through Network Ids in both directions.</summary>
[NetMessage]
public partial struct Ping
{
    public int Sequence;
    public Entity About;
}

/// <summary>A message of plain numbers.</summary>
[NetMessage]
public partial struct Chat
{
    public int Channel;
    public double Value;
}
