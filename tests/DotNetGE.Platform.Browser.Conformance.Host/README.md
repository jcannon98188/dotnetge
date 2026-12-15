# DotNetGE.Platform.Browser.Conformance.Host

A thin executable that runs the Platform Layer Conformance Suite against the managed half of the browser layer through `PlatformConformance.Run`. The `BrowserHarness` in this project drives `BrowserPlatformLayer` only through the real wire codecs (the messages the Shim sends, the commands the layer sends back) and a loopback backend that stands in for the Shim and Worker Host, so `dotnet run` on CoreCLR and the NativeAOT build prove the layer's behaviour without a browser. The same `BrowserHarness.cs` is linked into `DotNetGE.Platform.Browser.Conformance.Host.Wasm`, which swaps in a backend that goes through the real JavaScript.

- Role: the CoreCLR and NativeAOT hosts of the browser layer's conformance run (ADR 0020, ADR 0027).
- Ships: no, repo-only.
- Adding a project edge means editing `eng/dependencies.json` in the same change.

Allowed references: `DotNetGE.Conformance.Platform`, `DotNetGE.Platform.Browser`
