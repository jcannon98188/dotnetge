---
kind: spi
packages: DotNetGE.Core, DotNetGE.Platform.Headless
---
`DotNetGE.Core` adds Recordings (ADR 0020): the append-only `Recording` format (start state, Frame Requests and Input Batches, optional expected Platform Commands and World-hash checkpoints) with `RecordingStart`, `RecordedFrame` and `WorldHash`, and `Game.RestoreWorld` to start a Game from a World Snapshot. A reader skips unknown record types, refuses newer record versions and still reads older ones. The recorder (`FrameRecorder`, `RecorderOptions`) exists only where `DOTNETGE_RECORDER` is defined (every configuration but Release), so Release builds and packed packages carry no recorder.

`DotNetGE.Platform.Headless` adds `HeadlessPlatformLayer.Play` and `RecordingReplayer.Replay`, which replay a Recording over the virtual clock and report the first Platform Command or World-hash mismatch as a `ReplayMismatch`.
