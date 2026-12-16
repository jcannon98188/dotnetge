// Runs the published Mono WASM loopback-Transport conformance host under Node.
// Usage: node main.mjs <publish-dir>/wwwroot [--expect-count N] [--capability TAG] [--case NAME] [--list]
// The launcher is shared with the Smoke Cases host: it loads <publish-dir>/wwwroot/_framework/dotnet.js and runs the app.
import '../DotNetGE.Testing.Cases.Host.Wasm/main.mjs';
