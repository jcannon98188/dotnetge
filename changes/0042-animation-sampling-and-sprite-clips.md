---
kind: spi
packages: DotNetGE.Animation, DotNetGE.Sampling
---
Adds the animation library (ADR 0028). `DotNetGE.Sampling` gets `KeyframeTrack` (Step, Linear and Cubic Spline sampling of vectors and rotations), `Easing` and `CubicBezierEasing`, and `TimeMath` and `Playback` for loop, reverse and ping-pong clocks and marker crossings. `DotNetGE.Animation` gets the Sprite Clip Asset (`SpriteClip`, `SpriteClipFormat`, `SpriteClipLoader`), the `SpriteAnimator` Component, `AnimationSystems.Create` (writes the current `Sprite` each Frame) and Animation Events (`AnimationEvents.Of`).
