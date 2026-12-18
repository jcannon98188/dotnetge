using System;
using System.Collections.Generic;
using DotNetGE.FrameBench;
using DotNetGE.FrameBench.Cases;
using DotNetGE.Testing.Cases;

// `bench` measures the scenes and writes the report instead of running the Cases; `build.cmd frame-bench` is the way to run it for a stored result.
if (args.Length > 0 && args[0] == "bench")
{
    return BenchCommand.Run(args[1..], Console.Out);
}

// The host advertises a capability for each Backend whose adapter the machine lists; the GPU Cases that need another are skipped and the count check still applies. The Hardware Lane demands the adapters.
// It reads the line "Image adapter: NAME (Kind)." to learn what the Cases ran on, so that line keeps its form and the Direct3D 12 one is worded differently.
var capabilities = new List<string>();
foreach (var (kind, tag, variable, name, found) in new[]
{
    (BenchBackend.Vulkan, FrameBenchCapabilities.Vulkan, "DOTNETGE_REQUIRE_VULKAN", "Vulkan 1.3", "Image adapter"),
    (BenchBackend.D3D12, FrameBenchCapabilities.D3D12, "DOTNETGE_REQUIRE_D3D12", "Direct3D 12", "Direct3D 12 image adapter"),
})
{
    if (GpuContext.HasAdapter(kind))
    {
        Console.Out.WriteLine($"{found}: {GpuContext.Describe(kind)}.");
        capabilities.Add(tag);
    }
    else if (Environment.GetEnvironmentVariable(variable) == "1")
    {
        Console.Error.WriteLine($"{variable}=1 but no {name} adapter was found.");
        return 1;
    }
    else
    {
        Console.Out.WriteLine($"No {name} adapter found: the {kind} frame-bench Cases are skipped.");
    }
}

var arguments = new List<string>(args);
foreach (var tag in capabilities)
{
    arguments.Add("--capability");
    arguments.Add(tag);
}

return CaseHost.Run([.. arguments], GeneratedCases.All, Console.Out);
