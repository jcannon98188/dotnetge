using System;
using System.Collections.Generic;
using DotNetGE.Images.Cases;
using DotNetGE.Testing.Cases;

// `record-goldens` regenerates the goldens from the Vulkan reference Backend. It is the only way a golden changes: the Cases never write one, so a comparison cannot pass by updating
// its own expectation (ADR 0020). Review the diff of the images like any other change.
if (args.Length > 0 && args[0] == "record-goldens")
{
    return Goldens.Record(Console.Out);
}

// The host advertises a capability for each Backend whose adapter the machine lists, and the Cases that need another are skipped (the count check still applies). Without a Vulkan 1.3
// adapter the Vulkan Cases cannot run, and without Direct3D 12 (anywhere but Windows) the Direct3D 12 Cases cannot: CI demands the adapters it installed or that its OS has.
var capabilities = new List<string>();
foreach (var (kind, tag, variable, name) in new[]
{
    (ImageBackendKind.Vulkan, ImageCapabilities.Vulkan, "DOTNETGE_REQUIRE_VULKAN", "Vulkan 1.3"),
    (ImageBackendKind.D3D12, ImageCapabilities.D3D12, "DOTNETGE_REQUIRE_D3D12", "Direct3D 12"),
})
{
    if (ImageContext.HasAdapter(kind))
    {
        Console.Out.WriteLine($"Image adapter ({name}): {ImageContext.Describe(kind)}.");
        capabilities.Add(tag);
    }
    else if (Environment.GetEnvironmentVariable(variable) == "1")
    {
        Console.Error.WriteLine($"{variable}=1 but no {name} adapter was found.");
        return 1;
    }
    else
    {
        Console.Out.WriteLine($"No {name} adapter found: the {kind} image Cases are skipped.");
    }
}

var arguments = new List<string>(args);
foreach (var tag in capabilities)
{
    arguments.Add("--capability");
    arguments.Add(tag);
}

return CaseHost.Run([.. arguments], GeneratedCases.All, Console.Out);
