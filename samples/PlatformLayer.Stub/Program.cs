using System;
using DotNetGE.Conformance.Platform;
using PlatformLayerStub;

// Default: run the Platform Layer Conformance Suite against the stub layer (the flags are the standard Case host's: --list, --case, --expect-count ...).
// --verify-defects: also prove the suite fails a layer with each deliberate bug. --defect <Name>: run the suite against a layer with that bug.
if (args is ["--verify-defects"])
{
    return DefectCheck.Verify(Console.Out);
}

if (args is ["--defect", var name] && Enum.TryParse<StubDefects>(name, out var defect))
{
    return PlatformConformance.Run([], () => new StubHarness(defect), Console.Out);
}

return PlatformConformance.Run(args, () => new StubHarness(), Console.Out);
