using System;
using System.Collections.Generic;

namespace DotNetGE.Testing.Cases;

/// <summary>
/// One test in a Conformance Suite or another portable suite: a name, capability tags and a body (ADR 0020).
/// A Case is plain data plus a delegate, so any host can run it without reflection. Cases are normally not built by
/// hand: mark a static method with <see cref="CaseAttribute"/> and the source generator registers it.
/// </summary>
public sealed class Case
{
    /// <summary>Creates a Case. <paramref name="capabilities"/> are the capability tags a host must advertise for the Case to run.</summary>
    public Case(string name, IReadOnlyList<string> capabilities, Action body)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(body);
        Name = name;
        Capabilities = capabilities;
        Body = body;
    }

    /// <summary>The unique name of the Case, stable across runs: it is the key in the NDJSON, TRX and JUnit reports.</summary>
    public string Name { get; }

    /// <summary>Capability tags the host must advertise. A Case whose tags are not all advertised is skipped, not failed.</summary>
    public IReadOnlyList<string> Capabilities { get; }

    /// <summary>The Case body. It passes by returning and fails by throwing (normally through <see cref="Assert"/>).</summary>
    public Action Body { get; }
}

/// <summary>
/// Marks a static, parameterless, void method as a Case. The source generator in
/// <c>DotNetGE.Testing.Cases.Generators</c> registers it in the assembly's <c>GeneratedCases</c> registry.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class CaseAttribute : Attribute
{
    /// <summary>Marks a Case that requires the given capability tags (none means it runs on every host).</summary>
    public CaseAttribute(params string[] capabilities)
    {
        Capabilities = capabilities;
    }

    /// <summary>The required capability tags.</summary>
    public string[] Capabilities { get; }

    /// <summary>Overrides the default name, <c>Namespace.Type.Method</c>.</summary>
    public string? Name { get; set; }
}
