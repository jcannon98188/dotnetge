using System;
using DotNetGE.Testing.Cases;
using DotNetGE.Text.Rendering.Cases;

// `record-freetype [--check] [repo root]` records (or drift-checks) the FreeType Oracle; anything else runs the Cases.
if (args.Length > 0 && args[0] == "record-freetype")
{
    return FreeTypeRecorder.Run(args[1..], Console.Out);
}

return CaseHost.Run(args, GeneratedCases.All, Console.Out);
