using System;
using System.IO;
using System.Text;

namespace DotNetGE.Build.Tests;

/// <summary>A throwaway repo on disk that the checks can be pointed at.</summary>
internal sealed class FakeRepo : IDisposable
{
    public FakeRepo()
    {
        Root = Path.Combine(Path.GetTempPath(), "dngetest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public void Write(string relativePath, string content)
    {
        var path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
    }

    /// <summary>Adds a project under <paramref name="folder"/> named <paramref name="name"/>, optionally with a README stating its allowed references.</summary>
    public void AddProject(string folder, string name, string[]? projectRefs = null, string[]? packageRefs = null, string? readmeAllowed = "none")
    {
        var sb = new StringBuilder();
        sb.AppendLine("<Project Sdk=\"Microsoft.NET.Sdk\">");
        sb.AppendLine("  <ItemGroup>");
        foreach (var p in projectRefs ?? [])
        {
            sb.AppendLine($"    <ProjectReference Include=\"..\\{p}\\{p}.csproj\" />");
        }
        foreach (var p in packageRefs ?? [])
        {
            sb.AppendLine($"    <PackageReference Include=\"{p}\" />");
        }
        sb.AppendLine("  </ItemGroup>");
        sb.AppendLine("</Project>");
        Write($"{folder}/{name}/{name}.csproj", sb.ToString());
        if (readmeAllowed is not null)
        {
            Write($"{folder}/{name}/README.md", $"# {name}\n\nRole: test fixture.\n\nAllowed references: {readmeAllowed}\n");
        }
    }

    public void WriteAllowList(string json) => Write("eng/dependencies.json", json);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, true);
        }
        catch (UnauthorizedAccessException)
        {
            // git writes read-only object files; clear the attribute and retry.
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(Root, true);
        }
        catch (IOException)
        {
        }
    }
}
