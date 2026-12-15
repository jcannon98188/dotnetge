# DotNetGE.Platform.Browser.Cases

The wire-format suite of the browser Platform Layer: round trips, golden vectors and fuzzing of the codecs the Shim, the Worker Host and the managed layer share (ADR 0021).

- Role: ADR 0020's test of the browser message protocol's parsers. Runs on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Platform.Browser.Cases.Host` and `.Host.Wasm`), so the binary layouts are proven on the runtimes the layer ships on.
- `wire-vectors.json` holds hand-computed golden vectors of the Input Batch message, the Shim lifecycle messages and the Platform Command message. The JS side reads the same file (the `Platform.Browser.Shim` suite in headless Chromium), so neither half can change a layout alone.
- Covers: every vector decodes and re-encodes to the same bytes, truncated and inconsistent messages are rejected without throwing, out-of-range text and data references are rejected, unknown event kinds and opcodes follow the append-only rules, and random bytes never throw.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Platform.Browser.Wire`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Platform.Browser`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
