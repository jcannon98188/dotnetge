# DotNetGE.Testing.Cases

The Case model, runner and adapters. Reflection-free and portable to every host.

- Layer: `src/` (runtime).
- ADRs: 0020 (see `docs/adr/`).
- Target: net11.0.
- Ships: yes, as the package every Conformance Suite and every AOT or WASM suite builds on.
- Changing what this project may reference means editing `eng/dependencies.json` and the line below in the same change.

What is here:

- `Case` (a name, capability tags, a body) and `[Case]`, which marks a static void method. The generator in `DotNetGE.Testing.Cases.Generators` writes `<AssemblyName>.GeneratedCases.All`, so no host needs reflection to find Cases.
- `Assert`: the engine's own assertion API (no expression trees, no reflection). Approximate comparisons take a named tolerance.
- `CaseRunner`, `CaseHost`: run Cases on any host and write NDJSON. A host's `Main` is `return CaseHost.Run(args, GeneratedCases.All, Console.Out);`.
- `CaseAdapter`: support for the generated MSTest adapter (CoreCLR only; set `DotNetGECaseAdapterRegistries` to a semicolon-separated list of registry types in the test project).

Host flags: `--expect-count N` (fails the run unless exactly N Cases are registered, so a silently missed Case cannot pass), `--capability TAG` (repeatable), `--case NAME`, `--list`. Exit code 0 passed or skipped, 1 a Case failed or the run was invalid, 2 bad arguments.

NDJSON, one object per line, always with an `event` field:

- `run-start`: `registered`, and `expected` when `--expect-count` was given.
- `error`: `message`. The run fails (count mismatch, duplicate Case name, unknown `--case`, bad argument).
- `case`: `name`, `capabilities`, `outcome` (`passed`, `failed` or `skipped`), `durationMs`, and `message` (and `detail`, the full exception text, for exceptions that are not assertion failures).
- `run-end`: `total`, `passed`, `failed`, `skipped`, `ok`.
- `list` (with `--list`): `name`, `capabilities`.

`build.cmd convert-cases <ndjson> [--trx <file>] [--junit <file>]` turns a run into TRX or JUnit XML (dev tooling, in `eng/Build`).

Allowed references: none
