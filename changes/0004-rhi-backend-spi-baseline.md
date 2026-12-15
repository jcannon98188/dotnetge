---
kind: spi
packages: DotNetGE.Rhi, DotNetGE.Rhi.CommandStream, DotNetGE.Rhi.Null, DotNetGE.Conformance.Rhi
---
The Backend SPI (`IBackend`, `IBackendEncoder`, `DeviceFactory`), the Command Stream schema, writer and reader, the `NullBackend` that records the streams it accepts, and the API-semantics Backend Conformance Suite (`RhiConformance.Run`) are added, all in the Unstable tier. An out-of-tree Backend runs the suite against itself with `RhiConformance.Run(args, () => new MyBackend(), Console.Out)`.
