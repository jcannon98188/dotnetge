using System;
using System.Collections.Generic;

namespace DotNetGE.Testing.Cases;

/// <summary>
/// Support for the generated adapter that exposes Cases to the standard framework (MSTest) on CoreCLR. The adapter
/// itself is generated into the test project (it needs the framework's types); everything that does not is here.
/// </summary>
public static class CaseAdapter
{
    /// <summary>The environment variable listing the capability tags the CoreCLR adapter advertises, separated by semicolons.</summary>
    public const string CapabilitiesVariable = "DOTNETGE_CASE_CAPABILITIES";

    /// <summary>Joins several registries into one list.</summary>
    public static IReadOnlyList<Case> Combine(params IReadOnlyList<Case>[] registries)
    {
        ArgumentNullException.ThrowIfNull(registries);
        var all = new List<Case>();
        foreach (var registry in registries)
        {
            all.AddRange(registry);
        }

        return all;
    }

    /// <summary>Runs the Case named <paramref name="name"/>, advertising the capabilities in <see cref="CapabilitiesVariable"/>.</summary>
    public static CaseResult Execute(IReadOnlyList<Case> registry, string name)
    {
        ArgumentNullException.ThrowIfNull(registry);
        foreach (var @case in registry)
        {
            if (string.Equals(@case.Name, name, StringComparison.Ordinal))
            {
                var variable = Environment.GetEnvironmentVariable(CapabilitiesVariable) ?? string.Empty;
                return CaseRunner.Execute(@case, variable.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
        }

        return new CaseResult(name, CaseOutcome.Failed, "no Case is named " + name, null, 0);
    }
}
