---
kind: ticket
title: Packaging, versioning and API-stability policy
status: resolved
type: grilling
blocked_by: [40]
created: 2026-12-11
updated: 2026-12-15T04:14:19Z
---

## Question

Decide how the engine is packaged, versioned and kept stable for the games and out-of-tree code built on it.

Questions to settle:
- How packages are published and versioned (together or independently), and the public-API stability promise for an open-source engine whose API is not yet frozen.
- When the .NET baseline moves to .NET 12 and the browser to CoreCLR-WASM (ADR 0006), and the SDL3 version-bump policy (ADR 0007).
- The stability policy for the Backend SPI that out-of-tree console and community Backends build against (ADR 0008), and for the Platform Layer interface if it is a public SPI.
- The stability of the lighting WGSL modules each Renderer publishes for the particle package (ADR 0014), and whether and when the text package's internal shaper and atlas-source seams are opened (ADR 0015).
- Deprecation, breaking-change and release-note practice that works with agent contributors.

## Answer

Decided in ADR 0030 (glossary: Engine Version, Stable API, Unstable API, Interface Version, Change Fragment).

- **Versioning:** all published packages (including the Build SDK, generators and `Conformance.*`) share one Engine Version, tagged `vX.Y.Z`, published to nuget.org from the tagged-release workflow by trusted publishing (GitHub OIDC), `DotNetGE.` prefix reserved, deterministic builds with SourceLink and symbols; nightly prereleases on a separate feed; signing and SBOMs deferred.
- **Promise:** Stable (game-facing) and Unstable (all SPIs, Command Stream and browser message layouts, Renderer lighting modules) tiers enforced by an analyzer; `0.x` until a real game build and a green Hardware Lane justify 1.0; after 1.0 Stable breaks only in a major after a full minor of deprecation, Unstable may break in any minor with an "SPI changes" release-note section; public-API check and package diff in the Merge Gate.
- **SPIs:** each has an integer Interface Version checked at start-up or handshake; out-of-tree implementers pin an exact Engine Version and take the matching Conformance Suite; the stub sample is the migration template; promotion to Stable only by a later ADR after a real out-of-tree implementer exists. Text seams stay internal through 1.0.
- **Formats:** Content Packs, Recordings and Recorded Oracle Outputs carry a format version and Engine Version with strict matching and no cross-version loading; network peers must match Engine Version and Game build id; HMR Snapshots stay session-local.
- **Baseline moves:** .NET 12 and CoreCLR-WASM move together on a trigger (.NET 12 GA, CoreCLR-WASM nightly smoke green about four weeks, worker-hosting and cross-origin-isolation question answered), in one release with no multi-targeting, announced one release ahead. SDL3 is pinned to tagged releases only, patch bumps by bot PR gated on the Platform Layer suite and Hardware Lane, major versions need an ADR.
- **Releases:** on demand when the Hardware Lane is green on the release commit; one supported line before 1.0, latest minor plus security fixes for the previous major after.
- **Practice:** a Change Fragment per PR touching public API or an SPI, enforced by the Merge Gate, release notes generated from fragments, `[Obsolete]` with `DNGE` diagnostic ids naming replacement and removal version.
