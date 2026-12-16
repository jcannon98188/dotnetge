using System;
using DotNetGE.Conformance.Rhi;
using DotNetGE.Rhi.Vulkan;

// Without a Vulkan adapter the Backend cannot run: skip gracefully (the Cases that need no Backend still run), unless CI demands one.
var adapters = new VulkanAdapterSource().EnumerateAdapters();
if (adapters.Count == 0)
{
    if (Environment.GetEnvironmentVariable("DOTNETGE_REQUIRE_VULKAN") == "1")
    {
        Console.Error.WriteLine("DOTNETGE_REQUIRE_VULKAN=1 but no Vulkan 1.3 adapter was found.");
        return 1;
    }

    Console.Out.WriteLine("No Vulkan 1.3 adapter found: running only the Cases that need no Backend.");
    return RhiConformance.RunWithoutBackend(args, Console.Out);
}

Console.Out.WriteLine($"Vulkan adapter: {adapters[0].Name} ({adapters[0].Kind}).");
return RhiConformance.Run(args, () => new VulkanBackend(), Console.Out);
