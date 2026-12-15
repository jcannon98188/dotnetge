# The Game is tick-driven and gameplay lives in Systems

The Platform Layer calls the Game once per Frame; the core has no blocking loop of its own, and `Game` has no per-frame `Update`/`Draw` overrides, so gameplay logic lives in Systems. We chose this over MonoGame's overridable `Update`/`Draw` because the browser, and some mobile and console platforms, own the loop, and because a host called per Frame can swap code between Frames for hot reload. MonoGame users will expect the overrides and will not find them.

## Considered Options

- **MonoGame-style `Game` with `Update`/`Draw` overrides and a blocking `Run()`**: familiar, but cannot run in the browser and lets logic bypass the ECS split.
- **Builder/app model with no `Game` class (Bevy-style)**: purely systems-first, but loses the recognisable entry point.

## Consequences

- Amended by ADR 0031: a new `Input` Phase runs once per Frame before the Fixed Updates, for input routing and gesture recognition (glossary Phase and Frame updated).
