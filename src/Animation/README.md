# DotNetGE.Animation

Cosmetic animation evaluated into a derived pose. Never references a Renderer.

- Layer: `src/` (runtime).
- ADRs: 0028 (see `docs/adr/`).
- Target: net11.0.
- Contents (ADR 0028): the Sprite Clip Asset (`SpriteClip`, baked by `SpriteClipFormat` from JSON authoring text and loaded by `SpriteClipLoader`), the `SpriteAnimator` Component, the animation System (`AnimationSystems.Create`, Update Phase, variable time) that writes the current `Sprite` each Frame, and Animation Events (`AnimationEvents.Of(world)`) raised on the Frame a clip marker is crossed, including loop wraps and reversed or ping-pong playback. Animation is cosmetic: it is never replicated or predicted.
- Skeletal animation (ADR 0028): the `Skeleton` and `AnimationClip` Assets (`SkeletonFormat`, `AnimationClipFormat` and their loaders), the `Animator` Component (four slots of clips blended by weight, with crossfades, `PoseLayer`s and subtree joint masks), the derived `SkeletonPose` cache and `Poses` that read it (world and skin matrices, `Socket`s), three IK solvers in `IkSolvers` (two-bone with a pole, CCD with limits, look-at) driven by `IkConstraint` Components, and `SkeletalAnimationSystems.Create`, whose Systems evaluate clips, apply IK and publish each skeleton's Skin Palette to `SkinPalettes` in `DotNetGE.Graphics`. A Renderer reads that table and never references this package.
- API: every public type is `[Unstable]`; see `PublicAPI.Unshipped.txt`.
- Cases: `tests/DotNetGE.Animation.Cases`, including clips playing in a headless Game and poses compared with a reference over a sample skeleton.
- Root motion (ADR 0036): a clip baked with the importer's `RootMotionMode.Extract` carries the root joint's translation and rotation as root motion (`AnimationClip.HasRootMotion`, `RootDelta`, in a trailing section of the clip format that a clip without it does not have, so older clips keep their bytes), the pose holds the root joint where the clip starts, and the Animator exposes the move of each Frame as `RootPosition` and `RootRotation`, which the game applies to the Entity's Transform with `ApplyRootMotion` (nothing moves automatically, ADR 0028), so an Entity that applies it looks as the clip looked before the motion was taken out.
- Not here: state graphs, skeletal Animation Events, and Aseprite import. The glTF skin and animation importer is in `tools/Content.Build`.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

Allowed references: `DotNetGE.Core`, `DotNetGE.Core.Generators`, `DotNetGE.Graphics`, `DotNetGE.Sampling`
