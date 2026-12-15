using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using DotNetGE.Testing.Cases;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.TestingCases;

[TestClass]
public sealed class CaseHostTests
{
    private static readonly string[] None = [];

    private static readonly Case[] Cases =
    [
        new("a", None, () => { }),
        new("b", ["gpu"], () => { }),
        new("c", None, () => throw new InvalidOperationException("x")),
    ];

    private static (int ExitCode, string Output) Host(IReadOnlyList<Case> cases, params string[] args)
    {
        var writer = new StringWriter();
        var code = CaseHost.Run(args, cases, writer);
        return (code, writer.ToString());
    }

    [TestMethod]
    public void Exit_code_is_zero_when_every_Case_passes_or_is_skipped()
    {
        var (code, output) = Host(Cases.Take(2).ToArray());

        Assert.AreEqual(0, code);
        Assert.IsTrue(output.Contains("\"skipped\":1", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Exit_code_is_one_when_a_Case_fails()
    {
        Assert.AreEqual(1, Host(Cases).ExitCode);
    }

    [TestMethod]
    public void Capability_flags_advertise_capabilities()
    {
        var (code, output) = Host(Cases.Take(2).ToArray(), "--capability", "gpu");

        Assert.AreEqual(0, code);
        Assert.IsTrue(output.Contains("\"skipped\":0", StringComparison.Ordinal));
    }

    [TestMethod]
    public void Expect_count_flag_fails_the_run_on_a_mismatch()
    {
        Assert.AreEqual(0, Host(Cases.Take(2).ToArray(), "--expect-count", "2").ExitCode);
        Assert.AreEqual(1, Host(Cases.Take(2).ToArray(), "--expect-count", "3").ExitCode);
    }

    [TestMethod]
    public void Case_flag_runs_one_Case_by_name()
    {
        var (code, output) = Host(Cases, "--case", "a");

        Assert.AreEqual(0, code);
        Assert.AreEqual(1, output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(l => l.Contains("\"event\":\"case\"", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void List_flag_prints_one_NDJSON_line_per_Case_and_runs_nothing()
    {
        var (code, output) = Host(Cases, "--list");

        Assert.AreEqual(0, code);
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonDocument.Parse(l).RootElement).ToArray();
        CollectionAssert.AreEqual(new[] { "a", "b", "c" }, lines.Select(l => l.GetProperty("name").GetString()).ToArray());
        Assert.AreEqual("gpu", lines[1].GetProperty("capabilities")[0].GetString());
        Assert.IsTrue(lines.All(l => l.GetProperty("event").GetString() == "list"));
    }

    [TestMethod]
    public void Unknown_or_incomplete_arguments_exit_two_with_a_usage_error_line()
    {
        foreach (var bad in new[] { new[] { "--nope" }, new[] { "--expect-count" }, new[] { "--expect-count", "x" } })
        {
            var (code, output) = Host(Cases, bad);

            Assert.AreEqual(2, code);
            Assert.AreEqual("error", JsonDocument.Parse(output.Split('\n')[0]).RootElement.GetProperty("event").GetString());
        }
    }
}
