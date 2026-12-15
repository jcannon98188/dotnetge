using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DotNetGE.Tools.Bindgen;

/// <summary>
/// The command line of the generator: <c>sdl3 [--check] [--repo &lt;path&gt;]</c>. Without <c>--check</c> it writes the bindings into the
/// repository; with it, it writes nothing and fails when a committed file differs from what the headers and config generate (the drift gate).
/// </summary>
public static class Cli
{
    private const string ConfigPath = "tools/Tools.Bindgen/sdl3.bindgen.json";
    private const string HeaderDirectory = "tools/Tools.Bindgen/headers/sdl3";
    private const string BindingDirectory = "src/Bindings.Sdl3/Generated";
    private const string LayoutDirectory = "tests/DotNetGE.Bindings.Sdl3.Tests/Generated";
    private const string VulkanConfigPath = "tools/Tools.Bindgen/vulkan.bindgen.json";
    private const string VulkanHeaderDirectory = "tools/Tools.Bindgen/headers/vulkan";
    private const string VulkanBindingDirectory = "src/Bindings.Vulkan/Generated";
    private const string VulkanLayoutDirectory = "tests/DotNetGE.Bindings.Vulkan.Tests/Generated";

    /// <summary>Runs the command line; returns the process exit code (0 done or no drift, 1 drift or a failure, 2 bad arguments).</summary>
    public static int Run(string[] args, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        if (args.Length == 0 || args[0] is not ("sdl3" or "vulkan"))
        {
            return Usage(output);
        }

        var vulkan = args[0] == "vulkan";

        var check = false;
        string? repo = null;
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] == "--check")
            {
                check = true;
            }
            else if (args[i] == "--repo" && i + 1 < args.Length)
            {
                repo = args[++i];
            }
            else
            {
                return Usage(output);
            }
        }

        try
        {
            repo ??= FindRepo(Directory.GetCurrentDirectory());
            return vulkan ? Vulkan(Path.GetFullPath(repo), check, output) : Sdl3(Path.GetFullPath(repo), check, output);
        }
        catch (BindgenException error)
        {
            output.WriteLine("error: " + error.Message);
            return 1;
        }
        catch (IOException error)
        {
            output.WriteLine("error: " + error.Message);
            return 1;
        }
    }

    private static int Usage(TextWriter output)
    {
        output.WriteLine("usage: Bindgen <sdl3|vulkan> [--check] [--repo <path>]");
        return 2;
    }

    private static string FindRepo(string start)
    {
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DotNetGE.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new BindgenException("The repository root (the folder with DotNetGE.slnx) was not found above " + start + "; pass --repo.");
    }

    private static int Sdl3(string repo, bool check, TextWriter output)
    {
        var config = BindgenConfig.Load(Path.Combine(repo, ConfigPath));
        var headers = Path.Combine(repo, HeaderDirectory);
        var generated = Generator.Generate(config, name => ReadHeader(headers, name));

        var files = new List<(string Path, string Content)>();
        foreach (var file in generated.BindingFiles)
        {
            files.Add((Path.Combine(repo, BindingDirectory, file.Name), file.Content));
        }

        files.Add((Path.Combine(repo, LayoutDirectory, generated.LayoutFile.Name), generated.LayoutFile.Content));

        return Apply(repo, files, check, "sdl3", "SDL3", output);
    }

    private static int Vulkan(string repo, bool check, TextWriter output)
    {
        var config = VulkanBindgenConfig.Load(Path.Combine(repo, VulkanConfigPath));
        var headers = Path.Combine(repo, VulkanHeaderDirectory);
        var generated = VulkanGenerator.Generate(config, name => ReadHeader(headers, name));

        var files = new List<(string Path, string Content)>();
        foreach (var file in generated.BindingFiles)
        {
            files.Add((Path.Combine(repo, VulkanBindingDirectory, file.Name), file.Content));
        }

        files.Add((Path.Combine(repo, VulkanLayoutDirectory, generated.LayoutFile.Name), generated.LayoutFile.Content));
        return Apply(repo, files, check, "vulkan", "Vulkan", output);
    }

    private static int Apply(string repo, List<(string Path, string Content)> files, bool check, string command, string label, TextWriter output)
    {
        var drift = 0;
        foreach (var (path, content) in files)
        {
            var relative = Path.GetRelativePath(repo, path).Replace('\\', '/');
            var wanted = Text.Lf(content);
            var exists = File.Exists(path);
            var current = exists ? Text.Lf(File.ReadAllText(path)) : null;
            if (current == wanted)
            {
                continue;
            }

            if (check)
            {
                drift++;
                output.WriteLine(exists
                    ? $"{relative} is out of date: regenerate with `dotnet run --project tools/Tools.Bindgen -- {command}` and commit the result."
                    : $"{relative} is missing: generate it with `dotnet run --project tools/Tools.Bindgen -- {command}` and commit it.");
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, wanted, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                output.WriteLine("wrote " + relative);
            }
        }

        if (check && drift > 0)
        {
            output.WriteLine($"{drift} generated file(s) have drifted.");
            return 1;
        }

        output.WriteLine(check ? $"The {label} bindings are up to date." : $"The {label} bindings are up to date (written files listed above).");
        return 0;
    }

    private static string ReadHeader(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        if (!File.Exists(path))
        {
            throw new BindgenException($"The config reads header '{name}', which is not in {directory}.");
        }

        return File.ReadAllText(path);
    }
}
