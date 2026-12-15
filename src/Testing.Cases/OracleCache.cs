using System;
using System.IO;
using System.Text.Json;

namespace DotNetGE.Testing.Cases;

/// <summary>
/// Finds native Oracles (ADR 0020) in the git-ignored cache that <c>eng/Build</c>'s <c>oracles fetch</c> fills. A Case that needs one calls
/// <see cref="Require(string)"/>: when the Oracle is missing the Case is skipped loudly on a developer machine and fails in CI.
/// </summary>
/// <remarks>
/// Layout: <c>eng/oracles/.cache/&lt;name&gt;/</c> holds the fetched files and a <see cref="MarkerFile"/> written last, after the SHA-256 was verified.
/// Set <see cref="CacheVariable"/> to look elsewhere. CoreCLR dev and CI only: never shipped to a game and never used on AOT or WASM hosts.
/// </remarks>
public static class OracleCache
{
    /// <summary>The marker file the fetch script writes into an Oracle's directory once it is complete and verified.</summary>
    public const string MarkerFile = ".oracle.json";

    /// <summary>The environment variable that overrides the cache location.</summary>
    public const string CacheVariable = "DOTNETGE_ORACLE_CACHE";

    /// <summary>True when the process runs under CI (the <c>CI</c> environment variable, which GitHub Actions sets to <c>true</c>).</summary>
    public static bool IsCi => Environment.GetEnvironmentVariable("CI") is { } value && (value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1");

    /// <summary>The fetch command a missing-Oracle message points at.</summary>
    public const string FetchCommand = "dotnet run --project eng/Build -- oracles fetch";

    /// <summary>The default cache directory, or null when neither the environment variable nor the repo root can be found.</summary>
    public static string? DefaultCacheRoot()
    {
        if (Environment.GetEnvironmentVariable(CacheVariable) is { Length: > 0 } fromEnvironment)
        {
            return fromEnvironment;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "DotNetGE.slnx")))
            {
                return Path.Combine(dir.FullName, "eng", "oracles", ".cache");
            }
        }

        return null;
    }

    /// <summary>The directory of the fetched Oracle, or null when it is not in the cache.</summary>
    public static string? Find(string name, string? cacheRoot = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        cacheRoot ??= DefaultCacheRoot();
        if (cacheRoot is null)
        {
            return null;
        }

        var dir = Path.Combine(cacheRoot, name);
        return File.Exists(Path.Combine(dir, MarkerFile)) ? dir : null;
    }

    /// <summary>Returns the Oracle's directory, or skips the running Case (developer machine) or fails it (CI) when it is missing.</summary>
    public static string Require(string name) => Require(name, DefaultCacheRoot(), IsCi);

    /// <summary>The same as <see cref="Require(string)"/> with the cache location and the CI decision given.</summary>
    public static string Require(string name, string? cacheRoot, bool isCi)
    {
        if (Find(name, cacheRoot) is { } found)
        {
            return found;
        }

        var message = $"Oracle '{name}' is not in the Oracle cache ({cacheRoot ?? "no cache location found"}). Fetch it with: {FetchCommand}";
        if (isCi)
        {
            throw new CaseAssertionException("A missing Oracle fails CI (ADR 0020). " + message);
        }

        var skipped = "SKIPPED, Oracle missing: " + message;
        Console.Error.WriteLine(skipped);
        throw new CaseSkippedException(skipped);
    }

    /// <summary>Returns the full path of the Oracle's tool, with the same missing-Oracle behaviour as <see cref="Require(string)"/>.</summary>
    public static string RequireExecutable(string name) => RequireExecutable(name, DefaultCacheRoot(), IsCi);

    /// <summary>The same as <see cref="RequireExecutable(string)"/> with the cache location and the CI decision given.</summary>
    public static string RequireExecutable(string name, string? cacheRoot, bool isCi)
    {
        var dir = Require(name, cacheRoot, isCi);
        using var marker = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, MarkerFile)));
        if (!marker.RootElement.TryGetProperty("executable", out var executable) || executable.GetString() is not { Length: > 0 } relative)
        {
            throw new CaseAssertionException($"Oracle '{name}' has no executable (it is a corpus, not a tool); check the manifest in eng/oracles/manifest.json.");
        }

        return Path.Combine(dir, relative.Replace('/', Path.DirectorySeparatorChar));
    }
}
