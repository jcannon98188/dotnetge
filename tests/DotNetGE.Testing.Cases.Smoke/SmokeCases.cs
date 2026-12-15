using System.Linq;

namespace DotNetGE.Testing.Cases.Smoke;

/// <summary>
/// The portable smoke suite. CI expects exactly the number of Cases listed for it in <c>eng/case-counts.json</c>;
/// adding or removing a Case means changing both, so a silently missed Case fails the run.
/// </summary>
public static class SmokeCases
{
    [Case]
    public static void Arithmetic()
    {
        Assert.Equal(4, 2 + 2);
        Assert.True(40 + 2 == 42);
        Assert.Near(0.3, 0.1 + 0.2, 1e-9);
    }

    [Case]
    public static void Strings_and_sequences()
    {
        Assert.Equal("a-b", string.Join('-', "a", "b"));
        Assert.SequenceEqual(new[] { 1, 2, 3 }, new[] { 3, 2, 1 }.Order());
    }

    [Case]
    public static void Throws_reports_the_exception()
    {
        var e = Assert.Throws<System.ArgumentOutOfRangeException>(() => throw new System.ArgumentOutOfRangeException("x"));
        Assert.Equal("x", e.ParamName);
    }

    [Case]
    public static void Seeded_inputs_are_reproducible()
    {
        var seed = CaseSeed.Use();
        var first = new SeededRandom(seed);
        var second = new SeededRandom(seed);
        for (var i = 0; i < 64; i++)
        {
            Assert.Equal(first.NextUInt64(), second.NextUInt64());
        }
    }

    [Case("smoke.never-advertised", Name = "DotNetGE.Testing.Cases.Smoke.Skipped_without_its_capability")]
    public static void Skipped_without_its_capability()
    {
        Assert.Fail("runs only on a host that advertises smoke.never-advertised");
    }
}
