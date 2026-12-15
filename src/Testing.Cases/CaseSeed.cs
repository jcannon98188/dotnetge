using System;
using System.Globalization;

namespace DotNetGE.Testing.Cases;

/// <summary>
/// Seeds for Cases with random inputs (ADR 0020). A Case calls <see cref="Use"/> once and drives all its randomness from the result;
/// the runner then logs the seed in the report and, when the Case fails, prints a one-line command that reruns exactly that seed.
/// </summary>
/// <remarks>
/// Which seed a Case gets: the <c>--seed</c> flag of the host (or <see cref="SeedVariable"/>) when given, otherwise a value derived from the
/// Case name and a salt. The salt is <see cref="SaltVariable"/>, else <c>GITHUB_SHA</c>, else empty. So CI gets a fixed seed per commit,
/// the nightly lane sets the salt to its run id to get fresh seeds, and a developer machine gets the same seed every run until told otherwise.
/// </remarks>
public static class CaseSeed
{
    /// <summary>The environment variable that forces one seed on every Case in the run.</summary>
    public const string SeedVariable = "DOTNETGE_SEED";

    /// <summary>The environment variable that changes the derived seeds (the nightly lane sets it to its run id).</summary>
    public const string SaltVariable = "DOTNETGE_SEED_SALT";

    [ThreadStatic]
    private static Scope? s_current;

    /// <summary>When set (the host's <c>--seed</c> flag), every Case that uses a seed gets exactly this one.</summary>
    public static ulong? Override { get; set; }

    /// <summary>Returns the seed of the Case that is running and records it so the runner reports it. Call it from inside a Case only.</summary>
    public static ulong Use()
    {
        var scope = s_current ?? throw new InvalidOperationException("CaseSeed.Use must be called from inside a running Case.");
        scope.Seed ??= Resolve(scope.CaseName);
        return scope.Seed.Value;
    }

    /// <summary>The one-line command that reruns <paramref name="caseName"/> with <paramref name="seed"/>. It runs from the repo root on every OS.</summary>
    public static string RerunCommand(string caseName, ulong seed) =>
        "dotnet run --project eng/Build -- cases --hosts coreclr --case \"" + caseName + "\" --seed " + seed.ToString(CultureInfo.InvariantCulture);

    /// <summary>The seed a Case gets when nothing overrides it: a stable 64-bit hash (not <c>string.GetHashCode</c>, which differs per process) of the name and salt.</summary>
    public static ulong Derive(string caseName, string salt)
    {
        ArgumentNullException.ThrowIfNull(caseName);
        ArgumentNullException.ThrowIfNull(salt);
        var hash = 14695981039346656037UL;
        foreach (var c in caseName)
        {
            hash = (hash ^ c) * 1099511628211UL;
        }

        hash = (hash ^ 0xFF) * 1099511628211UL;
        foreach (var c in salt)
        {
            hash = (hash ^ c) * 1099511628211UL;
        }

        return new SeededRandom(hash).NextUInt64();
    }

    internal static Scope Begin(string caseName)
    {
        var scope = new Scope(caseName, s_current);
        s_current = scope;
        return scope;
    }

    internal static void End(Scope scope) => s_current = scope.Outer;

    private static ulong Resolve(string caseName)
    {
        if (Override is { } forced)
        {
            return forced;
        }

        if (ulong.TryParse(Environment.GetEnvironmentVariable(SeedVariable), NumberStyles.None, CultureInfo.InvariantCulture, out var fromEnvironment))
        {
            return fromEnvironment;
        }

        var salt = Environment.GetEnvironmentVariable(SaltVariable);
        if (string.IsNullOrEmpty(salt))
        {
            salt = Environment.GetEnvironmentVariable("GITHUB_SHA") ?? string.Empty;
        }

        return Derive(caseName, salt);
    }

    internal sealed class Scope
    {
        public Scope(string caseName, Scope? outer)
        {
            CaseName = caseName;
            Outer = outer;
        }

        public string CaseName { get; }

        public Scope? Outer { get; }

        public ulong? Seed { get; set; }
    }
}

/// <summary>A small deterministic generator (SplitMix64) so a seed reproduces the same inputs on every host, runtime and OS.</summary>
public struct SeededRandom
{
    private ulong _state;

    /// <summary>Starts the stream at <paramref name="seed"/>.</summary>
    public SeededRandom(ulong seed)
    {
        _state = seed;
    }

    /// <summary>The next 64 random bits.</summary>
    public ulong NextUInt64()
    {
        _state += 0x9E3779B97F4A7C15UL;
        var z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>A value in [0, <paramref name="exclusiveMax"/>). The tiny modulo bias is irrelevant for test inputs.</summary>
    public int NextInt(int exclusiveMax)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(exclusiveMax);
        return (int)(NextUInt64() % (ulong)exclusiveMax);
    }

    /// <summary>A value in [0, 1).</summary>
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));
}
