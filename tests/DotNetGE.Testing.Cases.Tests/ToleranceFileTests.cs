using System;
using System.IO;
using DotNetGE.Testing.Cases;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.TestingCases;

/// <summary>A test reads its named tolerance from the tolerance file beside it (ADR 0020), so the number lives in one reviewed place.</summary>
[TestClass]
public sealed class ToleranceFileTests
{
    private static string Write(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), "dnge-tol-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, json);
        return path;
    }

    [TestMethod]
    public void A_named_tolerance_is_read_from_the_file()
    {
        var path = Write("""{ "tolerances": { "manifold.point": { "value": 0.001, "reason": "float32" }, "raster.rms": { "value": 2.5, "reason": "AA" } } }""");

        var tolerances = ToleranceFile.Load(path);

        Assert.AreEqual(0.001, tolerances["manifold.point"]);
        Assert.AreEqual(2.5, tolerances["raster.rms"]);
    }

    [TestMethod]
    public void An_unknown_name_fails_the_Case_with_the_known_names_listed()
    {
        var tolerances = ToleranceFile.Load(Write("""{ "tolerances": { "a": { "value": 1, "reason": "r" } } }"""));

        var failure = Assert.ThrowsExactly<CaseAssertionException>(() => tolerances["nope"]);

        StringAssert.Contains(failure.Message, "nope");
        StringAssert.Contains(failure.Message, "a");
    }
}
