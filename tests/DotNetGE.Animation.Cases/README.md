# DotNetGE.Animation.Cases

The Animation suite: keyframe sampling, easing, loop and time maths, the Sprite Clip Asset and Sprite Clips playing in a headless Game, tested through the public API only.

- Role: ADR 0028's sampling library and Sprite Animator. Keyframe tracks, easing curves and marker crossings are compared with naive double-precision reference models written in the Case (the glTF 2.0 sampler, a bisection solve for the cubic Bezier, a walk along the timeline, a grid that checks every instant of a clock window). Sprite Clips are baked from authoring text by the content baker, mounted and loaded by the Asset Service and played by the animation System in a headless Game, and the Sprite each Frame shows and the Animation Events each Frame raises are checked against the Frames worked out by hand and against a step-by-step reference. Runs on CoreCLR, NativeAOT and Mono WASM (hosted by `DotNetGE.Animation.Cases.Host` and `.Host.Wasm`).
- Tolerances live in `tolerances.json`, each with its recorded reason, and are embedded so every host reads the same values.
- Covers: `SamplingCases` (Step, Linear and Cubic Spline tracks, rotations, shortest arc), `EasingCases` (the easing families, Bezier easing), `PlaybackCases` (wrapping, positions, marker crossings for forward, reverse and ping-pong playback), `ClipCases` (frame lookup, baked bytes, authoring text, refusals) and `PlayCases` (clips playing in a Game: frames shown, markers raised on the Frames they are crossed, speed, pause, clip change, clips not loaded yet).
- Skeletal animation: `PoseCases` and `PoseReference` compare the pose cache (local, world and skin matrices, blending, layers and masks) with a naive double-precision reference over a sample skeleton and clips; `SocketCases` check sockets follow their joints; `IkCases` check that each IK solution satisfies its constraint (reach, pole side, joint limits, aim) within the named tolerances of `tolerances.json`; `SkeletalPlayCases` play an Animator in a headless Game and read the published Skin Palette.
- Ships: no, repo-only.
- CI expects exactly the Case count in `eng/case-counts.json` (suite `Animation`); changing the suite means changing that file.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Animation`, `DotNetGE.Content.Build`, `DotNetGE.Core`, `DotNetGE.Graphics`, `DotNetGE.Platform.Headless`, `DotNetGE.Sampling`, `DotNetGE.Testing.Cases`, `DotNetGE.Testing.Cases.Generators`
