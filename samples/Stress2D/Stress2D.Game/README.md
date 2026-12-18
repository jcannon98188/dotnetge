# Stress2D.Game

The Game of the 2D stress demo (showcase-demos/13, ADR 0044): a sample that pushes the 2D renderer to the extreme with tens of thousands of animated sprites, large Particle systems and a physics-driven section, climbing a ladder of loads until the frame budget breaks. Every Launcher of the sample (desktop and browser) runs this one assembly; it holds no platform code and no renderer.

- Role: the portable `<Name>.Game` of ADR 0029. `StressHost` builds the Game for any Launcher. `StressLadder` is the ladder of steps (sprites, Particles, bodies), with the target step the frame time is judged at. `StressRules` holds the Systems that move the swarm and drive the ladder, and `Components` the data. A Rigid Body section runs on Physics2D beside the swarm.
- Measurable target: 50,000 sprites, 32,768 live Particles and 1,000 bodies at a 16.7 ms frame, stated in `StressLadder` and judged by `FrameBudget`. `StressReadout` is the text of the on-screen counter (entities, Particles, step, frame time, and whether the budget broke), so the counter and the Cases say the same thing.
- Drawing: the Game holds no renderer. `DrawList` reports what there is to draw, and `Stress2D.Presentation` draws it over Vulkan, Direct3D 12 and WebGPU.
- Determinism: the Game runs on the serial executor (`StressHost.DefaultOptions`) and its rules are deterministic, so a scripted Recording replays to the same World hash on CoreCLR, NativeAOT and Mono WASM (`tests/DotNetGE.Stress2D.Cases`).
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Physics2D`
