# DotNetGE.Sampling

Curves, easing, keyframe sampling, loop and time maths. No Components or Systems.

- Layer: `src/` (runtime).
- ADRs: 0028 (see `docs/adr/`).
- Target: net11.0.
- Contents: `KeyframeTrack` (Step, Linear and Cubic Spline sampling of vectors and rotations, following the glTF 2.0 sampler), `Easing` and `CubicBezierEasing` (the standard easing families and CSS-style cubic Bezier curves) and `TimeMath` with `Playback` (loop, reverse and ping-pong clocks, and the instants a marker is crossed within a window of the clock). Pure functions and value types; nothing here knows about Entities, Assets or a Game.
- API: every public type is `[Unstable]`; see `PublicAPI.Unshipped.txt`.
- Cases: `tests/DotNetGE.Animation.Cases` compares sampling, easing and marker crossings with naive reference models.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: none
