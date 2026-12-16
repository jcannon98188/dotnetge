# DotNetGE.Net.Loopback.Conformance.Host

A thin executable that runs the Transport Conformance Suite against the in-process loopback Transport through `TransportConformance.Run`: `dotnet run` on CoreCLR, and published with NativeAOT by the `cases` lane of `eng/Build`. The loopback runs over a hostile network (30 ms latency, 40 ms jitter, 16% loss, 20% reordering, a fixed seed), so the suite proves the Channel guarantees hold when the network misbehaves.

- Role: the CoreCLR and NativeAOT hosts of the loopback Transport's conformance run (ADR 0020, ADR 0027); the loopback must pass the suite it ships beside.
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Conformance.Net`, `DotNetGE.Net`
