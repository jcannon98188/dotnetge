using System;
using System.Collections.Generic;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Core.Cases;

/// <summary>
/// The fresh seeds of the nightly run (ADRs 0020 and 0027). The random Cases of this suite always run the fixed seeds, so the Merge Gate is deterministic and a regression
/// seed stays a regression seed. When the run is salted or its seeds are forced (the nightly lane sets <c>DOTNETGE_SEED_SALT</c>; a rerun passes <c>--seed</c>), they run
/// that many more seeds drawn from the Case's own seed, so a night explores inputs no earlier run saw and a failing one reproduces from the Case's rerun command.
/// </summary>
internal static class FreshSeeds
{
    /// <summary>True when the run asks for fresh seeds: a forced seed (flag or variable) or a salt.</summary>
    internal static bool Enabled(ulong? forced, string? seedVariable, string? saltVariable) =>
        forced.HasValue || !string.IsNullOrEmpty(seedVariable) || !string.IsNullOrEmpty(saltVariable);

    /// <summary><paramref name="count"/> seeds drawn from <paramref name="caseSeed"/>: the same ones for the same case seed, different ones for different case seeds.</summary>
    internal static IReadOnlyList<ulong> Draw(ulong caseSeed, int count)
    {
        var random = new SeededRandom(caseSeed);
        var seeds = new ulong[count];
        for (var i = 0; i < seeds.Length; i++)
        {
            seeds[i] = random.NextUInt64();
        }

        return seeds;
    }

    /// <summary>The extra seeds of the running Case: none unless the run asks for fresh ones. Call it from inside a Case only.</summary>
    internal static IReadOnlyList<ulong> For(int count) =>
        Enabled(
            CaseSeed.Override,
            Environment.GetEnvironmentVariable(CaseSeed.SeedVariable),
            Environment.GetEnvironmentVariable(CaseSeed.SaltVariable))
            ? Draw(CaseSeed.Use(), count)
            : [];
}
