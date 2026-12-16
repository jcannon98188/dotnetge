using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>The rerun command a failed random Case prints (ADR 0020) is a Case lane invocation: <c>cases --hosts coreclr --case NAME --seed N</c>.</summary>
[TestClass]
public sealed class CasesLaneRerunTests
{
    [TestMethod]
    public void The_Case_names_a_suite_host_lists_are_read_from_its_list_output()
    {
        var ndjson = """
            {"event":"list","name":"A.One","capabilities":[]}
            {"event":"list","name":"A.Two","capabilities":["gpu"]}
            """;

        CollectionAssert.AreEqual(new[] { "A.One", "A.Two" }, CasesLane.ListedNames(ndjson).ToArray());
    }

    [TestMethod]
    public void A_host_line_that_is_not_an_event_does_not_stop_the_list_being_read()
    {
        // The Vulkan and image hosts print the adapter they chose before the events (the Hardware Lane reads it back).
        var ndjson = "Vulkan adapter: NVIDIA GeForce RTX 2060 SUPER (Discrete).\n{\"event\":\"list\",\"name\":\"A.One\",\"capabilities\":[]}\n";

        CollectionAssert.AreEqual(new[] { "A.One" }, CasesLane.ListedNames(ndjson).ToArray());
    }

    [TestMethod]
    public void The_build_program_rejects_a_seed_that_is_not_a_number()
    {
        var output = new StringWriter();

        var exit = BuildProgram.Run(["cases", "--seed", "banana"], output);

        Assert.AreEqual(2, exit);
        StringAssert.Contains(output.ToString(), "--seed");
    }
}
