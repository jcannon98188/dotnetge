using DotNetGE.Ecs;

namespace DotNetGE.Core.Cases;

[Component]
public partial struct Position
{
    public int X;
    public int Y;
}

[Component]
public partial struct Velocity
{
    public float Dx;
    public float Dy;
    public float Dz;
}

[Component]
public partial struct Health
{
    public int Value;
}

/// <summary>A byte-sized Component, to exercise odd sizes next to 16-byte column alignment.</summary>
[Component]
public partial struct Small
{
    public byte Value;
}

/// <summary>A 64-byte Component, so few fit in a chunk.</summary>
[Component]
public partial struct Payload
{
    public long A0;
    public long A1;
    public long A2;
    public long A3;
    public long A4;
    public long A5;
    public long A6;
    public long A7;
}

[Component]
public partial struct Marker
{
}

[Component]
public partial struct Frozen
{
}
