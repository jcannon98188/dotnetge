---
kind: feature
packages: DotNetGE.Core
---
`DotNetGE.Core` adds the tick-driven `Game` host: `Game` owns one or more Worlds (`AddWorld`) and the `Services` they share, and is advanced one Frame at a time with no loop of its own. `GameOptions` sets the Fixed Update rate and the catch-up cap (`MaxFixedUpdatesPerFrame`): a Frame runs at most the cap and drops the excess time. `TimeService` reports the frame count, the elapsed time, the Fixed Update count and the Interpolation Alpha. `Game.Frame` itself is Unstable: a Platform Layer calls it, a game author does not.
