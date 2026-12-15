using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;

namespace DotNetGE.Build;

/// <summary>How the fetch script gets bytes; replaced in tests so no test needs the network.</summary>
public interface IOracleDownloader
{
    void Download(Uri source, string destinationFile);
}

/// <summary>The real downloader: https only, redirects followed (GitHub release assets redirect).</summary>
public sealed class HttpOracleDownloader : IOracleDownloader
{
    public void Download(Uri source, string destinationFile)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DotNetGE-oracle-fetch");
        using var response = client.GetAsync(source, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        using var file = File.Create(destinationFile);
        response.Content.CopyToAsync(file).GetAwaiter().GetResult();
    }
}

/// <summary>
/// The one managed Oracle fetch script (ADRs 0020 and 0029): downloads every Oracle in the manifest for this platform into the git-ignored
/// cache <c>eng/oracles/.cache/&lt;name&gt;/</c>, verifies its SHA-256 before anything is installed and writes the <c>.oracle.json</c> marker
/// last, so a half-fetched Oracle is never mistaken for a complete one.
/// </summary>
public static class OracleFetcher
{
    public const string MarkerFile = ".oracle.json";

    public static string CacheRoot(string repo) => Path.Combine(repo, OracleManifest.CacheRelativePath.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>The platform id a manifest artifact is keyed by on this machine: <c>win-x64</c>, <c>linux-x64</c> or <c>linux-arm64</c>.</summary>
    public static string CurrentPlatform() => CasesLane.RuntimeId();

    /// <summary>Fetches the named Oracles (all when <paramref name="names"/> is null) and returns the number of failures.</summary>
    public static int Fetch(string repo, string platform, IReadOnlyCollection<string>? names, IOracleDownloader downloader, TextWriter output)
    {
        var manifestPath = Path.Combine(repo, OracleManifest.RelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(manifestPath))
        {
            output.WriteLine($"error: {OracleManifest.RelativePath} does not exist.");
            return 1;
        }

        var problems = OracleManifest.Validate(File.ReadAllText(manifestPath));
        if (problems.Count > 0)
        {
            foreach (var problem in problems)
            {
                output.WriteLine(problem);
            }

            return problems.Count;
        }

        var manifest = OracleManifest.Load(repo);
        var failures = 0;
        foreach (var name in names ?? [])
        {
            if (manifest.Entries.All(e => e.Name != name))
            {
                output.WriteLine($"error: no Oracle named '{name}' in {OracleManifest.RelativePath}.");
                failures++;
            }
        }

        foreach (var entry in manifest.Entries.Where(e => names is null || names.Contains(e.Name)))
        {
            try
            {
                failures += FetchOne(repo, platform, entry, downloader, output) ? 0 : 1;
            }
            catch (Exception e) when (e is IOException or HttpRequestException or InvalidDataException or TaskCanceledException or UnauthorizedAccessException or FormatException)
            {
                output.WriteLine($"error: Oracle {entry.Name} {entry.Version}: {e.Message}");
                failures++;
            }
        }

        output.WriteLine(failures == 0 ? "Oracle fetch passed." : $"Oracle fetch failed: {failures} problem(s).");
        return failures;
    }

    private static bool FetchOne(string repo, string platform, OracleEntry entry, IOracleDownloader downloader, TextWriter output)
    {
        var artifact = OracleManifest.ArtifactFor(entry, platform);
        if (artifact is null)
        {
            output.WriteLine($"oracle {entry.Name} {entry.Version}: no artifact for {platform}; skipped (tests that need it skip on a developer machine and fail in CI).");
            return true;
        }

        var cache = CacheRoot(repo);
        var target = Path.Combine(cache, entry.Name);
        if (IsComplete(target, entry, artifact))
        {
            output.WriteLine($"oracle {entry.Name} {entry.Version}: up to date.");
            return true;
        }

        Directory.CreateDirectory(cache);
        var work = Path.Combine(cache, ".tmp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            output.WriteLine($"oracle {entry.Name} {entry.Version}: downloading {artifact.Source}");
            output.Flush();
            var download = Path.Combine(work, "download");
            downloader.Download(new Uri(artifact.Source), download);

            var actual = Convert.ToHexStringLower(HashFile(download));
            if (!string.Equals(actual, artifact.Sha256, StringComparison.Ordinal))
            {
                output.WriteLine($"error: Oracle {entry.Name} {entry.Version}: SHA-256 mismatch for {artifact.Source}. The manifest pins {artifact.Sha256} but the download is {actual}. Nothing was installed.");
                return false;
            }

            var staged = Path.Combine(work, "staged");
            Directory.CreateDirectory(staged);
            switch (artifact.Archive)
            {
                case "zip":
                    ZipFile.ExtractToDirectory(download, staged);
                    break;
                case "tar.gz":
                    using (var gzip = new GZipStream(File.OpenRead(download), CompressionMode.Decompress))
                    {
                        TarFile.ExtractToDirectory(gzip, staged, overwriteFiles: true);
                    }

                    break;
                default:
                    File.Copy(download, Path.Combine(staged, artifact.File!), overwrite: true);
                    break;
            }

            var executable = artifact.Executable is null ? null : artifact.Executable.Replace('\\', '/');
            if (executable is not null)
            {
                var exePath = Path.Combine(staged, executable.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(exePath))
                {
                    output.WriteLine($"error: Oracle {entry.Name} {entry.Version}: the download does not contain the executable {executable}. Nothing was installed.");
                    return false;
                }

                if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    File.SetUnixFileMode(exePath, File.GetUnixFileMode(exePath) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
                }
            }

            File.WriteAllText(Path.Combine(staged, MarkerFile), MarkerJson(entry, platform, artifact, executable));
            if (Directory.Exists(target))
            {
                Directory.Delete(target, recursive: true);
            }

            Directory.Move(staged, target);
            output.WriteLine($"oracle {entry.Name} {entry.Version}: installed in {Path.GetRelativePath(repo, target)} (SHA-256 verified).");
            return true;
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    private static bool IsComplete(string target, OracleEntry entry, OracleArtifact artifact)
    {
        var marker = Path.Combine(target, MarkerFile);
        if (!File.Exists(marker))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(marker));
            return doc.RootElement.GetProperty("version").GetString() == entry.Version && doc.RootElement.GetProperty("sha256").GetString() == artifact.Sha256;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or IOException)
        {
            return false;
        }
    }

    private static string MarkerJson(OracleEntry entry, string platform, OracleArtifact artifact, string? executable)
    {
        var fields = new Dictionary<string, string?>
        {
            ["name"] = entry.Name,
            ["version"] = entry.Version,
            ["platform"] = platform,
            ["sha256"] = artifact.Sha256,
            ["executable"] = executable,
        };
        return JsonSerializer.Serialize(fields.Where(f => f.Value is not null).ToDictionary(f => f.Key, f => f.Value!), MarkerOptions) + "\n";
    }

    private static readonly JsonSerializerOptions MarkerOptions = new() { WriteIndented = true };

    internal static byte[] HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return SHA256.HashData(stream);
    }
}
