using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using DotNetGE.Testing.Cases;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;
using CaseAssert = DotNetGE.Testing.Cases.Assert;

namespace DotNetGE.Tests.TestingCases;

/// <summary>ADR 0020: random inputs log their seed, and a failure prints a one-line command that reruns it.</summary>
[TestClass]
[DoNotParallelize]
public sealed class CaseSeedTests
{
    private static JsonElement RunOne(string name, Action body, string[]? hostArgs = null)
    {
        var writer = new StringWriter();
        var exit = CaseHost.Run([.. hostArgs ?? [], "--case", name], [new Case(name, [], body)], writer);
        _ = exit;
        return writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => JsonDocument.Parse(l).RootElement.Clone())
            .Single(e => e.GetProperty("event").GetString() == "case");
    }

    [TestCleanup]
    public void Reset() => CaseSeed.Override = null;

    [TestMethod]
    public void A_Case_that_draws_a_seed_logs_it_in_its_report_even_when_it_passes()
    {
        var used = 0UL;
        var line = RunOne("Suite.Random", () => used = CaseSeed.Use());

        Assert.AreEqual("passed", line.GetProperty("outcome").GetString());
        Assert.AreEqual(used.ToString(System.Globalization.CultureInfo.InvariantCulture), line.GetProperty("seed").GetString());
    }

    [TestMethod]
    public void A_Case_that_draws_no_seed_reports_none()
    {
        var line = RunOne("Suite.Plain", () => { });

        Assert.IsFalse(line.TryGetProperty("seed", out _));
    }

    [TestMethod]
    public void A_failing_random_Case_prints_a_one_line_command_that_reruns_its_seed()
    {
        var line = RunOne("Suite.Fuzz", () =>
        {
            CaseSeed.Use();
            CaseAssert.Fail("diverged");
        });

        var seed = line.GetProperty("seed").GetString();
        var expected = $"dotnet run --project eng/Build -- cases --hosts coreclr --case \"Suite.Fuzz\" --seed {seed}";
        Assert.AreEqual("failed", line.GetProperty("outcome").GetString());
        Assert.AreEqual(expected, line.GetProperty("rerun").GetString());
        StringAssert.Contains(line.GetProperty("message").GetString(), "diverged");
        StringAssert.Contains(line.GetProperty("message").GetString(), expected);
        Assert.IsFalse(line.GetProperty("rerun").GetString()!.Contains('\n', StringComparison.Ordinal), "the command is one line");
    }

    [TestMethod]
    public void A_passing_Case_has_no_rerun_command()
    {
        var line = RunOne("Suite.Fine", () => CaseSeed.Use());

        Assert.IsFalse(line.TryGetProperty("rerun", out _));
    }

    [TestMethod]
    public void The_seed_flag_makes_the_Case_see_exactly_that_seed()
    {
        var seen = 0UL;
        RunOne("Suite.Replay", () => seen = CaseSeed.Use(), ["--seed", "12345678901234567890"]);

        Assert.AreEqual(12345678901234567890UL, seen);
    }

    [TestMethod]
    public void Without_an_override_the_seed_is_fixed_per_Case_name_and_salt_and_differs_between_them()
    {
        Assert.AreEqual(CaseSeed.Derive("A.One", "sha1"), CaseSeed.Derive("A.One", "sha1"));
        Assert.AreNotEqual(CaseSeed.Derive("A.One", "sha1"), CaseSeed.Derive("A.Two", "sha1"));
        Assert.AreNotEqual(CaseSeed.Derive("A.One", "sha1"), CaseSeed.Derive("A.One", "sha2"), "a new commit or a nightly run gets fresh seeds");
    }

    [TestMethod]
    public void The_seed_drives_a_deterministic_random_stream()
    {
        var a = new SeededRandom(7);
        var b = new SeededRandom(7);

        for (var i = 0; i < 100; i++)
        {
            Assert.AreEqual(a.NextUInt64(), b.NextUInt64());
        }

        var c = new SeededRandom(8);
        Assert.AreNotEqual(new SeededRandom(7).NextUInt64(), c.NextUInt64());
        var range = new SeededRandom(1);
        for (var i = 0; i < 1000; i++)
        {
            var v = range.NextInt(10);
            Assert.IsTrue(v is >= 0 and < 10);
            var d = range.NextDouble();
            Assert.IsTrue(d is >= 0 and < 1);
        }
    }

    [TestMethod]
    public void Using_a_seed_outside_a_Case_is_an_error()
    {
        Assert.ThrowsExactly<InvalidOperationException>(() => CaseSeed.Use());
    }
}
