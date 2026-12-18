# Stress3D.Game

The Game of the 3D stress demo (showcase-demos ticket 14, ADR 0044): an arena of thousands of props and foliage and a crowd of skinned characters that walk it, with a ladder of twelve scale levels a player steps up and down. Every Launcher of the sample (desktop, browser) runs this one assembly; it holds no platform code and no renderer.

- Role: the portable `<Name>.Game` of ADR 0029. `StressHost` builds the Game for any Launcher (`DefaultOptions`, `RequestLevel`; `StressOptions.OnInput` is where a Launcher or a recorder sees each Frame's input). `Levels` is the ladder (500 to 128000 mesh instances, 8 to 640 of them characters). `Layout` places every prop and character as a pure function of its index (the R2 low-discrepancy sequence, in addition, multiplication and floor only, so a replay on any platform gets the same bits): level 0's props already cover the arena and each level fills in between them. `StressRules` holds the rules as Systems (the level steps when asked, the crowd walks, the camera turns, and a Frame that changes no level allocates nothing) and `Components` the data.
- `Budget` is the frame budget the demo judges itself against: one frame at 60 Hz (16.67 ms), a tolerance of 1 ms, the target level it is expected to hold on the reference machine, and `FrameMeter`, the rolling window of Frame times that says when the budget is broken (a mean over the limit across at least half a window). `BenchStats` turns the Frame times of a held level into the numbers the bench prints (mean, median, 95th percentile, worst, allocation) and says which level first broke the budget and whether the target was met. These are plain arithmetic with hand-worked Cases (`BenchCases`).
- Drawing: the Game holds no renderer. `StressOptions.ExtraSystems` is where a Launcher adds the Systems that draw it: `Stress3D.Presentation` does.
- Its Recording, `tests/recordings/stress-3d/stress-3d-session.dnrec`, replays with matching World-hash checkpoints in the `DotNetGE.Stress3D.Cases` suite on every host, and in the published browser Launcher.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`
