# DotNetGE.Rhi.Null.Tests

Tests of the null Backend: a generated MSTest adapter runs the RHI Conformance Suite's API-semantics Cases against it, and the tests written here assert on the Command Streams it records (frame layout, deferred destruction, chunked writes, asynchronous pipelines, capability tags), which the shipped suite cannot see.

- Role: CoreCLR only, MSTest on Microsoft.Testing.Platform (ADR 0020, ADR 0021). The same Cases also run on NativeAOT and Mono WASM through `DotNetGE.Rhi.Null.Host` and `DotNetGE.Rhi.Null.Host.Wasm`.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Conformance.Rhi`, `DotNetGE.Rhi`, `DotNetGE.Rhi.CommandStream`, `DotNetGE.Rhi.Null`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`, `MSTest`
