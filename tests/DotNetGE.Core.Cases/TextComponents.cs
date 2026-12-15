using DotNetGE.Ecs;

namespace DotNetGE.Core.Cases;

/// <summary>A Component with one text and some plain data around it.</summary>
[Component]
public partial struct Label
{
    public int Before;
    public TextHandle Text;
    public int After;
}

/// <summary>A struct inside a Component that itself holds a text, so the generator must follow nested fields.</summary>
public struct Titled
{
    public byte Flag;
    public TextHandle Title;
}

/// <summary>A Component with two texts, one of them inside a nested struct and one private.</summary>
[Component]
public partial struct Panel
{
    public long Id;
    public Titled Heading;
    private TextHandle _body;

    public TextHandle Body
    {
        get => _body;
        set => _body = value;
    }
}
