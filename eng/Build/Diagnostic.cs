namespace DotNetGE.Build;

/// <summary>A named, repo-level finding. Ids are stable (DNGE prefix, ADR 0030) so a failure can be looked up.</summary>
public sealed record Diagnostic(string Id, string Message, string? Path = null)
{
    public override string ToString() => (Path is null ? "" : Path + ": ") + $"error {Id}: {Message}";
}
