# DotNetGE.Rhi.CommandStream

The shared Command Stream schema, encoder and decoder used by the Null and WebGPU Backends.

- Layer: `src/` (runtime).
- ADRs: 0021 (see `docs/adr/`).
- Target: net11.0.
- Contents: the `Opcode` enum, the `CommandStreamWriter` and the strict `CommandStreamReader`, and `command-stream.schema`, the one declaration `DotNetGE.Rhi.CommandStream.Generators` turns into the layout table (`CommandSchema`), a typed encoder method per record on the writer, and the browser executor's JavaScript decoder (ADR 0021).
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Rhi.CommandStream.Generators`
