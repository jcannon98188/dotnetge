using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Hosting;

namespace DotNetGE.Core.Cases;

/// <summary>A Resource with plain data: the running score of the store Cases.</summary>
[Resource]
public partial struct Score
{
    public int Points;
    public int Hits;
}

/// <summary>A Resource that holds a text, so the Text Store sweep has to treat Resources as roots (ADR 0018).</summary>
[Resource]
public partial struct Banner
{
    public int Version;
    public TextHandle Text;
}

/// <summary>Three Resources the random store Systems fold their data into. A channel number picks one.</summary>
[Resource]
public partial struct ChannelA
{
    public long Value;
}

/// <inheritdoc cref="ChannelA"/>
[Resource]
public partial struct ChannelB
{
    public long Value;
}

/// <inheritdoc cref="ChannelA"/>
[Resource]
public partial struct ChannelC
{
    public long Value;
}

/// <summary>An Event with plain data.</summary>
[Event]
public partial struct Hit
{
    public int Amount;
    public int Source;
}

/// <summary>An Event that carries a text, so in-flight Events are roots of the sweep too.</summary>
[Event]
public partial struct Note
{
    public int Id;
    public TextHandle Text;
}

/// <summary>Two Events the random store Systems send and read.</summary>
[Event]
public partial struct SignalA
{
    public long Value;
}

/// <inheritdoc cref="SignalA"/>
[Event]
public partial struct SignalB
{
    public long Value;
}

/// <summary>
/// A Service whose state lives outside the World: a running total the Systems that take it exclusively add to. Because it is not in the World, a Snapshot
/// does not hold it, so the Cases that restore a World keep it out of what the World's data depends on.
/// </summary>
[Service]
public sealed class Ledger
{
    public long Total { get; set; }

    public int Calls { get; set; }
}

/// <summary>A Service with a scratch buffer: a System that uses it must not share it with another at the same moment, which is what taking it exclusively declares.</summary>
[Service]
public sealed class Scratch
{
    private readonly List<long> _values = [];

    /// <summary>Folds the numbers, in order, into one. The buffer is cleared first, so what it held before does not matter, but two Systems using it at once would corrupt each other.</summary>
    public long Fold(long a, long b, long c)
    {
        _values.Clear();
        _values.Add(a);
        _values.Add(b);
        _values.Add(c);
        var fold = 17L;
        foreach (var value in _values)
        {
            fold = unchecked((fold * 31) + value);
        }

        return fold;
    }
}

/// <summary>A Service with no state that two Systems may use at once.</summary>
[Service]
public sealed class Mixer
{
    public long Mix(long value) => unchecked((value * 6364136223846793005L) + 1442695040888963407L);
}
