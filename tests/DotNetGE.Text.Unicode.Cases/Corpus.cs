using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DotNetGE.Text.Unicode.Cases;

/// <summary>
/// The Unicode conformance files as embedded resources (ADR 0020). They are embedded because NativeAOT and Mono WASM hosts cannot read
/// the Oracle cache from disk. A corpus that was not in the cache when the project was built is skipped loudly on a developer machine
/// and fails the Case in CI, the same rule <see cref="Testing.Cases.OracleCache"/> applies to native Oracles.
/// </summary>
internal static class Corpus
{
    /// <summary>Reads every line of the named corpus file, for example <c>GraphemeBreakTest.txt</c>.</summary>
    public static IEnumerable<string> Lines(string file)
    {
        var stream = typeof(Corpus).Assembly.GetManifestResourceStream("corpus/" + file);
        if (stream is null)
        {
            var message = $"The Unicode corpus {file} was not embedded: it is not in the Oracle cache. Fetch it with: {Testing.Cases.OracleCache.FetchCommand}, then rebuild.";
            if (Testing.Cases.OracleCache.IsCi)
            {
                throw new Testing.Cases.CaseAssertionException("A missing Oracle fails CI (ADR 0020). " + message);
            }

            Console.Error.WriteLine("SKIPPED, Oracle missing: " + message);
            throw new Testing.Cases.CaseSkippedException("SKIPPED, Oracle missing: " + message);
        }

        return ReadAll(stream);
    }

    private static IEnumerable<string> ReadAll(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }
}
