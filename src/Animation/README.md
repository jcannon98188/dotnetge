# DotNetGE.Animation

Cosmetic animation evaluated into a derived pose. Never references a Renderer.

- Layer: `src/` (runtime).
- ADRs: 0028 (see `docs/adr/`).
- Target: net11.0.
- Contents (ADR 0028): the Sprite Clip Asset (`SpriteClip`, baked by `SpriteClipFormat` from JSON authoring text and loaded by `SpriteClipLoader`), the `SpriteAnimator` Component, the animation System (`AnimationSystems.Create`, Update Phase, variable time) that writes the current `Sprite` each Frame, and Animation Events (`AnimationEvents.Of(world)`) raised on the Frame a clip marker is crossed, including loop wraps and reversed or ping-pong playback. Animation is cosmetic: it is never replicated or predicted.
- API: every public type is `[Unstable]`; see `PublicAPI.Unshipped.txt`.
- Cases: `tests/DotNetGE.Animation.Cases`, including clips playing in a headless Game.
- Not here: skeletal animation, state graphs and Aseprite import.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Graphics`, `DotNetGE.Sampling`
