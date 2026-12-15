# DotNetGE.Conformance.Platform

The Platform Layer SPI Conformance Suite.

- Layer: `src/` (runtime).
- ADRs: 0016, 0020, 0030, 0033 (see `docs/adr/`).
- Target: net11.0.
- Ships: yes, as a package, so an out-of-tree Platform Layer can run the suite against itself with `PlatformConformance.Run(args, () => new MyHarness(), Console.Out)`.
- How a layer is driven: a layer owns the loop (ADR 0016) and its `Run` need not return, so the suite cannot just call it. The layer's author writes an `IPlatformLayerHarness` that plays the operating system around the layer: `Pump` lets it deliver Frames, `Suspend` and `Resume` fire the lifecycle callbacks, `SetSurface` changes the surface, `ReadStored` shows what is on disk. A callback-driven layer (browser, mobile) is driven by a harness that fires its callbacks; a blocking desktop layer by one that runs its loop on a thread. `samples/PlatformLayer.Stub` is a worked example; `tests/DotNetGE.Platform.Headless.Conformance.Host` wires up the headless layer.
- Contents: the lifecycle Cases (a final `Suspending` Frame, no Frames while suspended, `Resumed` on the way back), the Surface Cases (a zero-size Surface is reported with a new generation, and Frames continue), and the Storage Area Cases (a write completes in a later Frame, atomic replace, reads, the final Frame's writes are stored before suspension is acknowledged, a failed write leaves the old blob whole). Capability tags: `platform.core` and `platform.storage` for every layer, `platform.storage.faults` for a harness that can fail a write on request (`CanFailStorageWrites`).
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
