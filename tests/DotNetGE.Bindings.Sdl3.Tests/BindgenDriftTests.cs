using System;
using System.IO;
using DotNetGE.Tools.Bindgen;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Bindings.Sdl3.Tests;

/// <summary>
/// The drift gate: regenerating with no input change writes no diff, and a committed binding that no longer matches its headers and config fails.
/// </summary>
[TestClass]
public sealed class BindgenDriftTests
{
    private const string Config = """
        {
          // a tiny config for the command-line tests
          "version": "SDL 0.0.0",
          "headers": ["SDL_tiny.h"],
          "functions": ["SDL_Tiny"],
          "constants": ["SDL_TINY_*"],
        }
        """;

    private const string Header = """
        #define SDL_TINY_ONE 1
        extern SDL_DECLSPEC int SDLCALL SDL_Tiny(int x);
        """;

    private static string MakeRepo()
    {
        var root = Path.Combine(Path.GetTempPath(), "dotnetge-bindgen-" + Guid.NewGuid().ToString("N"));
        var tool = Path.Combine(root, "tools", "Tools.Bindgen");
        Directory.CreateDirectory(Path.Combine(tool, "headers", "sdl3"));
        File.WriteAllText(Path.Combine(tool, "sdl3.bindgen.json"), Config);
        File.WriteAllText(Path.Combine(tool, "headers", "sdl3", "SDL_tiny.h"), Header);
        File.WriteAllText(Path.Combine(root, "DotNetGE.slnx"), "<Solution />");
        return root;
    }

    private static (int Code, string Output) Run(params string[] args)
    {
        var output = new StringWriter();
        var code = Cli.Run(args, output);
        return (code, output.ToString());
    }

    private static string Binding(string root) => Path.Combine(root, "src", "Bindings.Sdl3", "Generated", "Sdl3.Constants.g.cs");

    [TestMethod]
    public void Generating_writes_the_binding_files_and_the_layout_table()
    {
        var root = MakeRepo();
        try
        {
            var (code, output) = Run("sdl3", "--repo", root);

            Assert.AreEqual(0, code, output);
            StringAssert.Contains(File.ReadAllText(Binding(root)), "public const int SDL_TINY_ONE = 1;");
            Assert.IsTrue(File.Exists(Path.Combine(root, "src", "Bindings.Sdl3", "Generated", "Sdl3.Functions.g.cs")));
            Assert.IsTrue(File.Exists(Path.Combine(root, "tests", "DotNetGE.Bindings.Sdl3.Tests", "Generated", "Sdl3Layout.g.cs")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void Regenerating_with_no_input_change_leaves_every_file_byte_for_byte_alone_and_the_check_passes()
    {
        var root = MakeRepo();
        try
        {
            Run("sdl3", "--repo", root);
            var before = File.ReadAllBytes(Binding(root));
            var stamp = File.GetLastWriteTimeUtc(Binding(root));

            var (regenerate, _) = Run("sdl3", "--repo", root);
            var (check, output) = Run("sdl3", "--check", "--repo", root);

            Assert.AreEqual(0, regenerate);
            Assert.AreEqual(0, check, output);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(Binding(root)));
            Assert.AreEqual(stamp, File.GetLastWriteTimeUtc(Binding(root)), "an unchanged file is not rewritten");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void The_check_fails_naming_the_file_when_a_committed_binding_was_edited_by_hand()
    {
        var root = MakeRepo();
        try
        {
            Run("sdl3", "--repo", root);
            File.AppendAllText(Binding(root), "// a hand edit\n");

            var (code, output) = Run("sdl3", "--check", "--repo", root);

            Assert.AreEqual(1, code);
            StringAssert.Contains(output, "Sdl3.Constants.g.cs");
            StringAssert.Contains(output, "out of date");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void The_check_fails_when_a_header_changed_since_the_bindings_were_generated()
    {
        var root = MakeRepo();
        try
        {
            Run("sdl3", "--repo", root);
            File.WriteAllText(Path.Combine(root, "tools", "Tools.Bindgen", "headers", "sdl3", "SDL_tiny.h"), Header.Replace("SDL_TINY_ONE 1", "SDL_TINY_ONE 2", StringComparison.Ordinal));

            var (code, output) = Run("sdl3", "--check", "--repo", root);

            Assert.AreEqual(1, code);
            StringAssert.Contains(output, "Sdl3.Constants.g.cs");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void The_check_fails_when_a_committed_binding_is_missing_and_does_not_write_anything()
    {
        var root = MakeRepo();
        try
        {
            var (code, output) = Run("sdl3", "--check", "--repo", root);

            Assert.AreEqual(1, code);
            StringAssert.Contains(output, "missing");
            Assert.IsFalse(File.Exists(Binding(root)), "--check never writes");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void The_check_ignores_line_endings_so_a_windows_checkout_compares_equal()
    {
        var root = MakeRepo();
        try
        {
            Run("sdl3", "--repo", root);
            File.WriteAllText(Binding(root), File.ReadAllText(Binding(root)).Replace("\n", "\r\n", StringComparison.Ordinal));

            var (code, output) = Run("sdl3", "--check", "--repo", root);

            Assert.AreEqual(0, code, output);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void An_unknown_command_or_option_is_a_usage_error()
    {
        Assert.AreEqual(2, Run("nope").Code);
        Assert.AreEqual(2, Run("sdl3", "--bogus").Code);
        Assert.AreEqual(2, Run().Code);
    }

    [TestMethod]
    public void A_config_error_is_reported_with_its_message_and_exit_code_one()
    {
        var root = MakeRepo();
        try
        {
            File.WriteAllText(Path.Combine(root, "tools", "Tools.Bindgen", "sdl3.bindgen.json"), Config.Replace("SDL_Tiny", "SDL_Missing", StringComparison.Ordinal));

            var (code, output) = Run("sdl3", "--repo", root);

            Assert.AreEqual(1, code);
            StringAssert.Contains(output, "SDL_Missing");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void The_committed_sdl3_bindings_match_the_committed_headers_and_config()
    {
        var root = RepoRoot();

        var (code, output) = Run("sdl3", "--check", "--repo", root);

        Assert.AreEqual(0, code, output);
    }

    internal static string RepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DotNetGE.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (DotNetGE.slnx) was not found above " + AppContext.BaseDirectory);
    }
}
