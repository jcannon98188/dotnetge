# DotNetGE.Rhi.CommandStream

The shared Command Stream schema, encoder and decoder used by the Null and WebGPU Backends.

- Layer: `src/` (runtime).
- ADRs: 0021 (see `docs/adr/`).
- Target: net11.0.
- Contents: the opcode table and handwritten per-opcode schema (`Opcode`, `CommandSchema`), the `CommandStreamWriter` and the strict `CommandStreamReader`. The schema is handwritten for now; the generator that derives encoders, decoders and the browser-side replay table from one source is a later ticket.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
