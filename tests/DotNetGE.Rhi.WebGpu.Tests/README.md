# DotNetGE.Rhi.WebGpu.Tests

Tests of the browser Backend that need no browser: the Backend runs behind the Device against a fake executor that records every Frame stream and answers with Completion Records the test writes.

- Frame layout (the Queue segment, each submitted encoder, then `EndFrame`), the upload arena for large writes, asynchronous pipeline readiness and failure, `CompletedFrameCount`, readback, a Completion Record larger than the drain buffer, device loss and Error records, and the capability set.
- The Completion Record codec, with the golden bytes that `tests/DotNetGE.Rhi.WebGpu.Host.Wasm/executor-cases.mjs` asserts on the JavaScript side.
- Role: CoreCLR only, MSTest on Microsoft.Testing.Platform (ADR 0020, ADR 0021). The Backend runs the Backend Conformance Suite in headless Chromium through `DotNetGE.Rhi.WebGpu.Host.Wasm`.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Rhi`, `DotNetGE.Rhi.CommandStream`, `DotNetGE.Rhi.WebGpu`, `MSTest`
