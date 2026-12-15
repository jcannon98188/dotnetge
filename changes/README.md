# Change Fragments

A Change Fragment is the one place a user-visible change is described (ADR 0030). The Merge Gate requires one whenever a
pull request changes a package's public API files (`PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt` in each
`src/` project), and the release notes are generated from the fragments, so nobody writes them by hand.

Add `changes/<short-name>.md` in the pull request:

```markdown
---
kind: feature
packages: DotNetGE.Core, DotNetGE.Gui
---
Adds `World.Count`, the number of live entities.
```

## Front matter

| Field      | Value                                                                                             |
| ---------- | ------------------------------------------------------------------------------------------------- |
| `kind`     | `breaking`, `feature`, `fix` or `spi`                                                             |
| `packages` | Comma-separated package ids (`DotNetGE.*`) the change touches. Every changed package must be named. |

- `breaking`: a Stable API was removed or changed incompatibly. The body must be a migration note with a **before** and an
  **after** fenced code block.
- `feature`: a Stable API was added.
- `fix`: behaviour changed with no public API change. Needs no API file change, so no fragment is demanded, but write one
  for anything a user would want to read in the release notes.
- `spi`: an Unstable (SPI) API changed: a backend, platform or generator contract. It is listed in its own section of the
  release notes. A tier is declared in source with `[UnstableApi]` and appears as an `[unstable]` prefix in the API files.

## Which kind is allowed

The repo aims at the `<EngineVersion>` in the root `Directory.Build.props`, the version of the next release.

- 0.x: any minor version may break, so every kind is allowed.
- 1.0 and later: a `breaking` fragment only in a major release (`X.0.0`); `feature` and `spi` only when the patch is `0`;
  `fix` always.

## Checking locally

```
build fragments --base origin/main
```

The gate looks at what the pull request adds relative to the merge base with `--base`. At release time the fragments are
rendered into `RELEASE_NOTES.md` by `build release`.
