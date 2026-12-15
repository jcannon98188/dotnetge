using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

[TestClass]
public sealed class FragmentGateTests
{
    private const string Before = "```csharp\nworld.Spawn(a);\n```\n\n```csharp\nworld.Spawn(in a);\n```\n";

    private static ChangeFragment Fragment(string kind, string packages = "DotNetGE.Core", string body = "Note.\n") =>
        ChangeFragment.Parse("changes/x.md", $"---\nkind: {kind}\npackages: {packages}\n---\n{body}").Fragment!;

    private static ChangeSet Change(
        string version,
        string? baseShipped,
        string? baseUnshipped,
        string? headShipped,
        string? headUnshipped,
        params ChangeFragment[] fragments) => new(
            version,
            new Dictionary<string, ApiFiles> { ["src/Core"] = new(baseShipped, baseUnshipped) },
            new Dictionary<string, ApiFiles> { ["src/Core"] = new(headShipped, headUnshipped) },
            fragments);

    private static string[] Ids(IEnumerable<Diagnostic> diagnostics) => diagnostics.Select(d => d.Id).ToArray();

    [TestMethod]
    public void A_stable_api_addition_without_a_fragment_fails_the_gate()
    {
        var diagnostics = FragmentGate.Check(Change("0.1.0", "", "", "", "N.A\n"));

        CollectionAssert.AreEqual(new[] { "DNGE0201" }, Ids(diagnostics));
        StringAssert.Contains(diagnostics[0].Message, "DotNetGE.Core");
        StringAssert.Contains(diagnostics[0].Message, "feature");
    }

    [TestMethod]
    public void A_stable_api_addition_with_a_feature_fragment_for_that_package_passes()
    {
        var diagnostics = FragmentGate.Check(Change("0.1.0", "", "", "", "N.A\n", Fragment("feature")));

        Assert.IsEmpty(diagnostics);
    }

    [TestMethod]
    public void A_fragment_for_a_different_package_does_not_match()
    {
        var diagnostics = FragmentGate.Check(Change("0.1.0", "", "", "", "N.A\n", Fragment("feature", "DotNetGE.Rhi")));

        CollectionAssert.AreEqual(new[] { "DNGE0201" }, Ids(diagnostics));
    }

    [TestMethod]
    public void A_fragment_of_the_wrong_kind_does_not_match()
    {
        var diagnostics = FragmentGate.Check(Change("0.1.0", "", "", "", "N.A\n", Fragment("fix")));

        CollectionAssert.AreEqual(new[] { "DNGE0201" }, Ids(diagnostics));
    }

    [TestMethod]
    public void No_api_change_needs_no_fragment()
    {
        Assert.IsEmpty(FragmentGate.Check(Change("0.1.0", "N.A\n", "", "N.A\n", "")));
    }

    [TestMethod]
    public void Promoting_unshipped_lines_to_shipped_is_not_an_api_change()
    {
        Assert.IsEmpty(FragmentGate.Check(Change("0.1.0", "", "N.A\n", "N.A\n", "")));
    }

    [TestMethod]
    public void Removing_a_shipped_stable_api_needs_a_breaking_fragment()
    {
        var withoutFragment = FragmentGate.Check(Change("0.2.0", "N.A\n", "", "N.A\n", "*REMOVED*N.A\n"));
        var withFeature = FragmentGate.Check(Change("0.2.0", "N.A\n", "", "N.A\n", "*REMOVED*N.A\n", Fragment("feature")));
        var withBreaking = FragmentGate.Check(Change("0.2.0", "N.A\n", "", "N.A\n", "*REMOVED*N.A\n", Fragment("breaking", body: Before)));

        CollectionAssert.AreEqual(new[] { "DNGE0201" }, Ids(withoutFragment));
        StringAssert.Contains(withoutFragment[0].Message, "breaking");
        CollectionAssert.AreEqual(new[] { "DNGE0201" }, Ids(withFeature));
        Assert.IsEmpty(withBreaking);
    }

    [TestMethod]
    public void Reworking_an_api_that_never_shipped_is_an_addition_not_a_break()
    {
        var diagnostics = FragmentGate.Check(Change("0.1.0", "", "N.A\n", "", "N.B\n", Fragment("feature")));

        Assert.IsEmpty(diagnostics);
    }

    [TestMethod]
    public void After_one_point_zero_a_stable_break_is_only_allowed_in_a_major_version()
    {
        var inMinor = FragmentGate.Check(Change("1.2.0", "N.A\n", "", "N.A\n", "*REMOVED*N.A\n", Fragment("breaking", body: Before)));
        var inMajor = FragmentGate.Check(Change("2.0.0", "N.A\n", "", "N.A\n", "*REMOVED*N.A\n", Fragment("breaking", body: Before)));

        CollectionAssert.AreEqual(new[] { "DNGE0202" }, Ids(inMinor));
        StringAssert.Contains(inMinor[0].Message, "1.2.0");
        Assert.IsEmpty(inMajor);
    }

    [TestMethod]
    public void After_one_point_zero_a_stable_addition_needs_a_minor_version_and_not_a_patch()
    {
        var inPatch = FragmentGate.Check(Change("1.2.1", "", "", "", "N.A\n", Fragment("feature")));
        var inMinor = FragmentGate.Check(Change("1.3.0", "", "", "", "N.A\n", Fragment("feature")));

        CollectionAssert.AreEqual(new[] { "DNGE0202" }, Ids(inPatch));
        Assert.IsEmpty(inMinor);
    }

    [TestMethod]
    public void Unstable_api_changes_need_an_spi_fragment_and_may_break_in_any_minor()
    {
        var addition = FragmentGate.Check(Change("1.3.0", "", "", "", "[unstable] N.S\n"));
        var breakWithFeature = FragmentGate.Check(Change("1.3.0", "[unstable] N.S\n", "", "[unstable] N.S\n", "*REMOVED*[unstable] N.S\n", Fragment("feature")));
        var breakWithSpi = FragmentGate.Check(Change("1.3.0", "[unstable] N.S\n", "", "[unstable] N.S\n", "*REMOVED*[unstable] N.S\n", Fragment("spi")));

        CollectionAssert.AreEqual(new[] { "DNGE0201" }, Ids(addition));
        StringAssert.Contains(addition[0].Message, "spi");
        CollectionAssert.AreEqual(new[] { "DNGE0201" }, Ids(breakWithFeature));
        Assert.IsEmpty(breakWithSpi);
    }

    [TestMethod]
    public void A_breaking_fragment_without_before_and_after_code_is_rejected()
    {
        var diagnostics = FragmentGate.Check(Change("0.2.0", "N.A\n", "", "N.A\n", "*REMOVED*N.A\n", Fragment("breaking", body: "It changed.\n")));

        CollectionAssert.AreEqual(new[] { "DNGE0204" }, Ids(diagnostics));
    }

    [TestMethod]
    public void A_malformed_fragment_is_reported_with_its_reason()
    {
        Assert.IsNull(ChangeFragment.Parse("changes/a.md", "no front matter").Fragment);
        Assert.AreEqual("DNGE0203", ChangeFragment.Parse("changes/a.md", "no front matter").Diagnostic!.Id);
        Assert.AreEqual("DNGE0203", ChangeFragment.Parse("changes/a.md", "---\nkind: tweak\npackages: DotNetGE.Core\n---\nx\n").Diagnostic!.Id);
        Assert.AreEqual("DNGE0203", ChangeFragment.Parse("changes/a.md", "---\nkind: fix\n---\nx\n").Diagnostic!.Id);
        Assert.AreEqual("DNGE0203", ChangeFragment.Parse("changes/a.md", "---\nkind: fix\npackages: DotNetGE.Core\n---\n\n").Diagnostic!.Id);
    }

    [TestMethod]
    public void An_unparseable_engine_version_is_reported()
    {
        var diagnostics = FragmentGate.Check(Change("banana", "", "", "", "N.A\n", Fragment("feature")));

        CollectionAssert.AreEqual(new[] { "DNGE0202" }, Ids(diagnostics));
    }
}
