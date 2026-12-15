using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>The fragments lane against a real git repo: base branch, then a change on top of it.</summary>
[TestClass]
public sealed class FragmentLaneTests
{
    private static void Git(string root, params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false" }.Concat(args))
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.AreEqual(0, p.ExitCode, "git " + string.Join(' ', args) + ": " + err.Result);
    }

    private static FakeRepo BaseRepo(string engineVersion = "0.1.0")
    {
        var repo = new FakeRepo();
        repo.Write("Directory.Build.props", $"<Project><PropertyGroup><EngineVersion>{engineVersion}</EngineVersion></PropertyGroup></Project>");
        repo.Write("src/Core/PublicAPI.Shipped.txt", "");
        repo.Write("src/Core/PublicAPI.Unshipped.txt", "");
        Git(repo.Root, "init", "-q", "-b", "main");
        Git(repo.Root, "add", "-A");
        Git(repo.Root, "commit", "-q", "-m", "base");
        Git(repo.Root, "checkout", "-q", "-b", "change");
        return repo;
    }

    private static int Run(FakeRepo repo, out string output)
    {
        var writer = new StringWriter();
        var exit = BuildProgram.Run(["fragments", "--repo", repo.Root, "--base", "main"], writer);
        output = writer.ToString();
        return exit;
    }

    [TestMethod]
    public void A_stable_api_change_without_a_fragment_fails_the_lane()
    {
        using var repo = BaseRepo();
        repo.Write("src/Core/PublicAPI.Unshipped.txt", "DotNetGE.Core.World\n");

        var exit = Run(repo, out var output);

        Assert.AreEqual(1, exit, output);
        StringAssert.Contains(output, "error DNGE0201");
    }

    [TestMethod]
    public void The_same_change_with_a_matching_fragment_passes()
    {
        using var repo = BaseRepo();
        repo.Write("src/Core/PublicAPI.Unshipped.txt", "DotNetGE.Core.World\n");
        repo.Write("changes/world.md", "---\nkind: feature\npackages: DotNetGE.Core\n---\nAdds World.\n");

        var exit = Run(repo, out var output);

        Assert.AreEqual(0, exit, output);
    }

    [TestMethod]
    public void A_fragment_that_was_already_on_the_base_does_not_count()
    {
        using var repo = new FakeRepo();
        repo.Write("Directory.Build.props", "<Project><PropertyGroup><EngineVersion>0.1.0</EngineVersion></PropertyGroup></Project>");
        repo.Write("changes/old.md", "---\nkind: feature\npackages: DotNetGE.Core\n---\nOld.\n");
        Git(repo.Root, "init", "-q", "-b", "main");
        Git(repo.Root, "add", "-A");
        Git(repo.Root, "commit", "-q", "-m", "base");
        Git(repo.Root, "checkout", "-q", "-b", "change");
        repo.Write("src/Core/PublicAPI.Unshipped.txt", "DotNetGE.Core.World\n");

        var exit = Run(repo, out var output);

        Assert.AreEqual(1, exit, output);
    }

    [TestMethod]
    public void A_change_that_leaves_the_api_alone_passes_without_a_fragment()
    {
        using var repo = BaseRepo();
        repo.Write("src/Core/Internal.cs", "class X {}");

        Assert.AreEqual(0, Run(repo, out var output), output);
    }

    [TestMethod]
    public void An_unknown_base_ref_fails_with_a_clear_message()
    {
        using var repo = BaseRepo();
        var writer = new StringWriter();

        var exit = BuildProgram.Run(["fragments", "--repo", repo.Root, "--base", "no-such-ref"], writer);

        Assert.AreEqual(2, exit);
        StringAssert.Contains(writer.ToString(), "no-such-ref");
    }
}
