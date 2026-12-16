using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>The one process helper of the build program: what it echoes (never a secret), what it returns and what it can read from git.</summary>
[TestClass]
public sealed class ProcTests
{
    [TestMethod]
    public void The_value_after_api_key_is_never_echoed()
    {
        var line = Proc.Describe("dotnet", ["nuget", "push", "a.nupkg", "--api-key", "s3cret", "--source", "feed"]);

        Assert.AreEqual("dotnet nuget push a.nupkg --api-key *** --source feed", line);
    }

    [TestMethod]
    public void A_redaction_list_names_the_options_whose_value_is_hidden()
    {
        var line = Proc.Describe("tool", ["--token", "abc", "--api-key", "visible"], ["--token"]);

        Assert.AreEqual("tool --token *** --api-key visible", line);
    }

    [TestMethod]
    public void Run_echoes_the_command_and_returns_the_exit_code()
    {
        var output = new StringWriter();

        var exit = Proc.Dotnet(RepoPaths.Root, output, "--version");

        Assert.AreEqual(0, exit);
        StringAssert.Contains(output.ToString(), "> dotnet --version");
    }

    [TestMethod]
    public void Capture_returns_the_standard_output_and_echoes_it_only_when_asked()
    {
        var quiet = new StringWriter();
        var loud = new StringWriter();

        var (exit, stdout) = Proc.Capture(RepoPaths.Root, "dotnet", ["--version"], quiet);
        Proc.Capture(RepoPaths.Root, "dotnet", ["--version"], loud, echoStdout: true);

        Assert.AreEqual(0, exit);
        Assert.IsTrue(stdout.Trim().Length > 0);
        Assert.IsFalse(quiet.ToString().Contains(stdout.Trim(), System.StringComparison.Ordinal), quiet.ToString());
        StringAssert.Contains(loud.ToString(), stdout.Trim());
    }

    [TestMethod]
    public void Head_is_unknown_outside_a_git_repo()
    {
        using var repo = new FakeRepo();

        Assert.AreEqual("unknown", Proc.Head(repo.Root));
    }
}
