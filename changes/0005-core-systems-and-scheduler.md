---
kind: feature
packages: DotNetGE.Core
---
`DotNetGE.Core` adds Systems and the deterministic scheduler: `[System(Phase)]` methods with `[Before]`, `[After]`, `[InSet]`, `[With<T>]` and `[Without<T>]`, the `Phase` list, `SystemDescriptor` with declared Component access, `Schedule` (constraint and System Set ordering, dependencies from access conflicts, sync points for Command Buffers) and the `SerialExecutor` and `ParallelExecutor`, which must give identical Worlds.
