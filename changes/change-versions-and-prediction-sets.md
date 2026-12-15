---
kind: feature
packages: DotNetGE.Core
---
Adds Change Versions and Prediction Sets (ADR 0013). A World now counts Change Versions (`World.ChangeVersion`): the scheduler gives each System the next version in serial order and stamps the chunk columns it declares it writes, so every executor assigns the same values. `Chunk.GetVersion` and `Chunk.Changed` read the stamps, and `[Changed<T>]` on a generated System narrows its Query to chunks written since it last ran (`SystemContext.LastRunVersion`). The filter is chunk-granular and conservative, and a System that writes `T` itself always sees its own chunks as changed. `World.TryGetTickVersion` maps a Fixed Update tick to the version counter at its end, for the latest 1024 ticks.

The `Schedule` constructor takes an optional list of Prediction Set names (System Set names). `PredictionRunner` re-runs such a set over a range of ticks from an Exclusive System, on any executor: write Queries are narrowed to Entities tagged `Predicted`, Command Buffers are discarded and Systems see a tick-scoped `SystemContext.Time`. `RewindRing` (Unstable) holds the last 60 ticks of the columns the set writes, so a Client can rewind and replay. The ring is keyed by Entity handle in the core; the networking package keys it by Network Id.
