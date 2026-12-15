---
kind: spi
packages: DotNetGE.Core, DotNetGE.Platform.Headless
---
`DotNetGE.Core` adds the Platform Layer SPI: `IPlatformLayer`, `PlatformInfo`, `FrameRequest`, `SurfaceDescription`, `InputBatch` with its blittable `InputEvent`s and text arena, and the `PlatformService` through which Systems read the current Frame Request and Input Batch and issue `PlatformCommand`s. `DotNetGE.Platform.Headless` adds `HeadlessPlatformLayer`, the managed reference layer: a virtual clock advanced only by `Step`, scripted input delivered in simulated time, a recorded list of Platform Commands and a resizable Surface. `Run` returns at once and the Game thread is whichever thread calls `Step`.
