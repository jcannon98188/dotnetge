using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>
/// ADR 0020: every approximate comparison has a named tolerance recorded beside the test. Tightening needs no review; loosening needs a recorded reason.
/// A tolerance file is <c>{ "tolerances": { "name": { "value": 0.001, "reason": "...", "loosened": [ { "from": .., "to": .., "reason": ".." } ] } } }</c>.
/// </summary>
[TestClass]
public sealed class ToleranceRuleTests
{
    private const string File1 = "tests/Physics/tolerances.json";

    private static string Doc(double value, string reason = "Box2D v3 uses float32 and so do we", string loosened = "") =>
        "{ \"tolerances\": { \"manifold.point\": { \"value\": " + value.ToString(System.Globalization.CultureInfo.InvariantCulture) + ", \"reason\": \"" + reason + "\"" + (loosened.Length == 0 ? string.Empty : ", \"loosened\": [" + loosened + "]") + " } } }";

    [TestMethod]
    public void A_new_tolerance_with_a_reason_is_accepted()
    {
        Assert.AreEqual(0, ToleranceRules.Check(File1, null, Doc(0.001)).Count);
    }

    [TestMethod]
    public void A_new_tolerance_without_a_reason_is_rejected()
    {
        var diagnostics = ToleranceRules.Check(File1, null, Doc(0.001, reason: ""));

        Assert.AreEqual("DNGE0024", diagnostics.Single().Id);
        StringAssert.Contains(diagnostics.Single().Message, "manifold.point");
        StringAssert.Contains(diagnostics.Single().Message, "reason");
    }

    [TestMethod]
    public void A_non_positive_or_missing_value_is_rejected()
    {
        Assert.AreEqual("DNGE0024", ToleranceRules.Check(File1, null, Doc(0)).Single().Id);
        Assert.AreEqual("DNGE0024", ToleranceRules.Check(File1, null, "{ \"tolerances\": { \"x\": { \"reason\": \"r\" } } }").Single().Id);
    }

    [TestMethod]
    public void Tightening_needs_no_review_and_no_reason_change()
    {
        Assert.AreEqual(0, ToleranceRules.Check(File1, Doc(0.001), Doc(0.0005)).Count);
        Assert.AreEqual(0, ToleranceRules.Check(File1, Doc(0.001), Doc(0.001)).Count);
    }

    [TestMethod]
    public void Loosening_without_a_recorded_reason_is_rejected_and_names_both_values()
    {
        var diagnostics = ToleranceRules.Check(File1, Doc(0.001), Doc(0.01));

        Assert.AreEqual("DNGE0024", diagnostics.Single().Id);
        StringAssert.Contains(diagnostics.Single().Message, "manifold.point");
        StringAssert.Contains(diagnostics.Single().Message, "0.001");
        StringAssert.Contains(diagnostics.Single().Message, "0.01");
        StringAssert.Contains(diagnostics.Single().Message, "loosened");
    }

    [TestMethod]
    public void Loosening_with_a_new_recorded_reason_is_accepted()
    {
        var loosened = "{ \"from\": 0.001, \"to\": 0.01, \"reason\": \"Jolt switched to a different contact solver in 5.3\" }";

        Assert.AreEqual(0, ToleranceRules.Check(File1, Doc(0.001), Doc(0.01, loosened: loosened)).Count);
    }

    [TestMethod]
    public void Loosening_that_reuses_an_old_loosening_entry_or_has_a_blank_reason_is_rejected()
    {
        var old = "{ \"from\": 0.001, \"to\": 0.01, \"reason\": \"old reason\" }";
        var blank = "{ \"from\": 0.001, \"to\": 0.01, \"reason\": \"  \" }";
        var wrongFrom = "{ \"from\": 0.5, \"to\": 0.01, \"reason\": \"a reason\" }";

        Assert.AreEqual(1, ToleranceRules.Check(File1, Doc(0.001), Doc(0.01, loosened: blank)).Count);
        Assert.AreEqual(1, ToleranceRules.Check(File1, Doc(0.001), Doc(0.01, loosened: wrongFrom)).Count);
        // Loosen from 0.01 to 0.1 while only the stale 0.001 to 0.01 entry exists.
        Assert.AreEqual(1, ToleranceRules.Check(File1, Doc(0.01, loosened: old), Doc(0.1, loosened: old)).Count);
    }

    [TestMethod]
    public void The_check_tolerances_command_compares_the_working_tree_with_a_git_ref()
    {
        using var repo = new FakeRepo();
        Git(repo, "init", "-q", "-b", "main");
        repo.Write(File1, Doc(0.001));
        Git(repo, "add", "-A");
        Git(repo, "-c", "user.name=t", "-c", "user.email=t@example.test", "commit", "-q", "-m", "base");
        var output = new StringWriter();

        repo.Write(File1, Doc(0.0005));
        Assert.AreEqual(0, BuildProgram.Run(["oracles", "check-tolerances", "--base", "HEAD", "--repo", repo.Root], output), output.ToString());

        repo.Write(File1, Doc(0.05));
        output = new StringWriter();
        Assert.AreEqual(1, BuildProgram.Run(["oracles", "check-tolerances", "--base", "HEAD", "--repo", repo.Root], output));
        StringAssert.Contains(output.ToString(), "DNGE0024");
    }

    private static void Git(FakeRepo repo, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = repo.Root, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var text = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.AreEqual(0, p.ExitCode, "git " + string.Join(' ', args) + ": " + text);
    }
}
