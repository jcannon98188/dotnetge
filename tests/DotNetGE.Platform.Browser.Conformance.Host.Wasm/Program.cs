using System;
using DotNetGE.Conformance.Platform;
using System.Runtime.Versioning;
using DotNetGE.Platform.Browser.Conformance.Host;

[assembly: SupportedOSPlatform("browser")]

// `--echo-game` starts the Shim's test Game and returns at once (the runtime stays alive and the Worker Host drives the Game);
// anything else runs the Platform Layer Conformance Suite against the layer with the real JavaScript Worker Host behind it.
if (args.Length > 0 && args[0] == "--echo-game")
{
    EchoGame.Start();
    return 0;
}

return PlatformConformance.Run(args, () => new BrowserHarness(new JsBackend()), Console.Out);
