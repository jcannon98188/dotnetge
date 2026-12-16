# DotNetGE.Rhi.CommandStream.Generators

The Command Stream schema generator: `DotNetGE.Rhi.CommandStream` references it as an analyzer.

- Layer: `src/` (runtime build tooling).
- ADRs: 0021, 0029 (see `docs/adr/`).
- Target: netstandard2.0.
- It reads `command-stream.schema` (an `AdditionalFiles` item of `DotNetGE.Rhi.CommandStream`, one record per line) and emits `CommandSchema.g.cs` (the layout table), `CommandStreamEncoding.g.cs` (the typed encoder, one extension method per record on `CommandStreamWriter`) and `command-stream.g.mjs` (the browser decoder, `decodeStream`, which a generated C# constant carries). The C# files are compiled into the assembly; the checked-in JavaScript under `src/Rhi.WebGpu/js` is held equal to what the real schema generates by a test.
- Diagnostics: `DNGECS001` (error) a malformed field, `DNGECS002` (error) a malformed record, `DNGECS003` (error) an opcode or name declared twice, `DNGECS004` (error) a field name declared twice in one record.
- Golden generated-source tests live in `tests/DotNetGE.Rhi.CommandStream.Generators.Tests`.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `Microsoft.CodeAnalysis.CSharp`
