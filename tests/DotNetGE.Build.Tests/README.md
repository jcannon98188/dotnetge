# DotNetGE.Build.Tests

Repo-only tests of the repo's own machinery: the dependency allow-list, README and "no mobile" checks
(`eng/Build`, `RepoChecks`), the banned-API and AOT-analyzer MSBuild rules (built against throwaway
fixture projects), and the real repo layout.

- Role: Merge Gate architecture tests (ADRs 0027, 0029, 0033). CoreCLR only, MSTest on Microsoft.Testing.Platform (ADR 0020).
- Ships: no, repo-only.
- Adding a package or a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Api.Analyzers`, `DotNetGE.Build`, `Microsoft.CodeAnalysis.CSharp`, `MSTest`
