# DotNetGE.Rhi.Null

The Null Backend: records the Command Streams it accepts.

- Layer: `src/` (runtime).
- ADRs: 0008, 0020 (see `docs/adr/`).
- Target: net11.0.
- Contents: `NullBackend`, which accepts every call, draws nothing and records each Frame's Command Stream as a `RecordedFrame` that tests decode and assert on; `NullBackendOptions` can delay pipeline readiness to exercise asynchronous pipeline creation.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Rhi`, `DotNetGE.Rhi.CommandStream`
