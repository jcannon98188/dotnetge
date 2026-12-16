using System;
using System.Linq;
using DotNetGE.Images.Cases;
using DotNetGE.Testing.Cases;

// `record-goldens` regenerates the goldens from the Vulkan reference Backend. It is the only way a golden changes: the Cases never write one, so a comparison cannot pass by updating
// its own expectation (ADR 0020). Scene names after the command limit it to those scenes. Review the diff of the images like any other change.
if (args.Length > 0 && args[0] == "record-goldens")
{
    return Goldens.Record(Console.Out, args.Skip(1).ToArray());
}

// Without a Vulkan 1.3 adapter the Cases cannot run: they are skipped (the count check still applies), unless CI demands an adapter. CI installs one (Mesa lavapipe) on the Linux lanes.
if (!ImageContext.HasAdapter())
{
    if (Environment.GetEnvironmentVariable("DOTNETGE_REQUIRE_VULKAN") == "1")
    {
        Console.Error.WriteLine("DOTNETGE_REQUIRE_VULKAN=1 but no Vulkan 1.3 adapter was found.");
        return 1;
    }

    Console.Out.WriteLine("No Vulkan 1.3 adapter found: every image Case is skipped.");
    return CaseHost.Run(args, GeneratedCases.All, Console.Out);
}

Console.Out.WriteLine($"Image adapter: {ImageContext.Describe()}.");
return CaseHost.Run(args.Concat(["--capability", ImageCapabilities.Vulkan]).ToArray(), GeneratedCases.All, Console.Out);
