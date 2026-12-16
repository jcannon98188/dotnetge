using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace DotNetGE.Build;

/// <summary>
/// The one place the build program starts a child process (ADR 0029): run it with its output inherited, capture its standard output, or read the commit at HEAD. Every command line is echoed
/// to the build output first, with the value after an option in <see cref="RedactedOptions"/> (a NuGet API key) replaced by <c>***</c>.
/// </summary>
public static class Proc
{
    /// <summary>The options whose following argument is a secret and is never echoed.</summary>
    public static readonly IReadOnlyList<string> RedactedOptions = ["--api-key"];

    /// <summary>The command line as it is echoed: <c>file arg arg</c>, with the argument after each of <paramref name="redactedOptions"/> (default <see cref="RedactedOptions"/>) hidden.</summary>
    public static string Describe(string file, IEnumerable<string> arguments, IReadOnlyCollection<string>? redactedOptions = null)
    {
        var redacted = redactedOptions ?? RedactedOptions;
        var list = arguments.ToArray();
        var shown = list.Select((a, i) => i > 0 && redacted.Contains(list[i - 1], StringComparer.Ordinal) ? "***" : a);
        return file + " " + string.Join(' ', shown);
    }

    /// <summary>Runs <paramref name="file"/> with its output going where this process's goes and returns its exit code.</summary>
    public static int Run(string workingDirectory, TextWriter output, string file, IEnumerable<string> arguments, IReadOnlyCollection<string>? redactedOptions = null)
    {
        var list = arguments.ToArray();
        output.WriteLine("> " + Describe(file, list, redactedOptions));
        output.Flush();
        var psi = new ProcessStartInfo(file) { WorkingDirectory = workingDirectory, UseShellExecute = false };
        foreach (var a in list)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start " + file);
        process.WaitForExit();
        return process.ExitCode;
    }

    /// <summary><c>dotnet</c> with <paramref name="arguments"/>: <see cref="Run"/> for the one tool every lane calls.</summary>
    public static int Dotnet(string workingDirectory, TextWriter output, params string[] arguments) => Run(workingDirectory, output, "dotnet", arguments);

    /// <summary>
    /// Runs <paramref name="file"/> and returns its exit code and standard output. The output is written to <paramref name="output"/> too when <paramref name="echoStdout"/> is set
    /// (a build's output is for the reader; a browser run's is NDJSON the lane summarises).
    /// </summary>
    public static (int Exit, string Stdout) Capture(string workingDirectory, string file, IEnumerable<string> arguments, TextWriter output, bool echoStdout = false, IReadOnlyCollection<string>? redactedOptions = null)
    {
        var list = arguments.ToArray();
        output.WriteLine("> " + Describe(file, list, redactedOptions));
        output.Flush();
        var psi = new ProcessStartInfo(file) { WorkingDirectory = workingDirectory, UseShellExecute = false, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var a in list)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start " + file);
        var stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (echoStdout)
        {
            output.Write(stdout);
        }

        return (process.ExitCode, stdout);
    }

    /// <summary>The commit at HEAD of the repo at <paramref name="repo"/>, or <c>unknown</c> when git is missing or it is not a repo.</summary>
    public static string Head(string repo)
    {
        try
        {
            var psi = new ProcessStartInfo("git", "rev-parse HEAD") { WorkingDirectory = repo, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            using var process = Process.Start(psi)!;
            var text = process.StandardOutput.ReadToEnd().Trim();
            process.WaitForExit();
            return process.ExitCode == 0 && text.Length > 0 ? text : "unknown";
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "unknown";
        }
    }
}
