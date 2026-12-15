# DotNetGE.Rhi.CommandStream.Tests

Tests of the Command Stream wire format: the record layout, the writer's schema checks, and the decoder's behaviour on valid, truncated and random bytes.

- Role: CoreCLR only, MSTest on Microsoft.Testing.Platform (ADR 0020, ADR 0021).
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Rhi.CommandStream`, `MSTest`
