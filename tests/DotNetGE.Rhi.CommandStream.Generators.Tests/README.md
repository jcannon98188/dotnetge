# DotNetGE.Rhi.CommandStream.Generators.Tests

CoreCLR-only MSTest tests of the Command Stream schema generator (ADR 0021, ADR 0020).

- Golden generated-source tests: a small schema becomes the expected `CommandSchema.g.cs`, `CommandStreamEncoding.g.cs` and `command-stream.g.mjs` in `Golden/`; another test generates from the real `command-stream.schema` and requires the JavaScript decoder checked in under `src/Rhi.WebGpu/js` to be identical. Rerun with `DOTNETGE_UPDATE_GOLDEN=1` to rewrite the goldens and that JavaScript, and review the diff.
- Diagnostics: each of `DNGECS001` to `DNGECS004` is produced by a malformed schema.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Rhi.CommandStream.Generators`, `Microsoft.CodeAnalysis.CSharp`, `MSTest`
