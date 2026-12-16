using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Images.Cases;
using DotNetGE.Testing.Cases;

// `record-goldens` regenerates the goldens from the Vulkan reference Backend. It is the only way a golden changes: the Cases never write one, so a comparison cannot pass by updating
// its own expectation (ADR 0020). Scene names after the command limit it to those scenes. Review the diff of the images like any other change.
if (args.Length > 0 && args[0] == "record-goldens")
{
    return Goldens.Record(Console.Out, args.Skip(1).ToArray());
}

// The host advertises a capability for each Backend whose adapter the machine lists, and the Cases that need another are skipped (the count check still applies). Without a Vulkan 1.3
// adapter the Vulkan Cases cannot run, and without Direct3D 12 (anywhere but Windows) the Direct3D 12 Cases cannot: CI demands the adapters it installed or that its OS has.
var capabilities = new List<string>();
// The Hardware Lane reads the line "Image adapter: NAME (Kind)." to learn what the Vulkan Cases ran on, so that line keeps its form and the Direct3D 12 one is worded differently.
foreach (var (kind, tag, variable, name, found) in new[]
{
    (ImageBackendKind.Vulkan, ImageCapabilities.Vulkan, "DOTNETGE_REQUIRE_VULKAN", "Vulkan 1.3", "Image adapter"),
    (ImageBackendKind.D3D12, ImageCapabilities.D3D12, "DOTNETGE_REQUIRE_D3D12", "Direct3D 12", "Direct3D 12 image adapter"),
})
{
    if (ImageContext.HasAdapter(kind))
    {
        Console.Out.WriteLine($"{found}: {ImageContext.Describe(kind)}.");
        capabilities.Add(tag);
    }
    else if (Environment.GetEnvironmentVariable(variable) == "1")
    {
        Console.Error.WriteLine($"{variable}=1 but no {name} adapter was found.");
        return 1;
    }
    else
    {
        Console.Out.WriteLine(kind == ImageBackendKind.Vulkan ? "No Vulkan 1.3 adapter found: every image Case is skipped." : $"No {name} adapter found: the {kind} image Cases are skipped.");
    }
}

// The Particle Cases read the GPU pool back through a test-only hook that Release builds do not contain (ADR 0014): they run only where it is compiled in.
if (ParticleImageCapabilities.HookCompiledIn)
{
    capabilities.Add(ParticleImageCapabilities.Readback);
}

var arguments = new List<string>(args);
foreach (var tag in capabilities)
{
    arguments.Add("--capability");
    arguments.Add(tag);
}

return CaseHost.Run([.. arguments], GeneratedCases.All, Console.Out);
