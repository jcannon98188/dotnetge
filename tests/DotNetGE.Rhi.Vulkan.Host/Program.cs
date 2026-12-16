using System;
using System.Linq;
using DotNetGE.Conformance.Rhi;
using DotNetGE.Rhi;
using DotNetGE.Rhi.Vulkan;

// Without a Vulkan adapter the Backend cannot run: skip gracefully (the Cases that need no Backend still run), unless CI demands one.
// DOTNETGE_VULKAN_ADAPTER chooses the adapter: unset runs on the first one, `software` or `hardware` pick a kind (the Hardware Lane sets `hardware`, ADR 0027,
// so a machine whose real GPU has no usable driver fails instead of quietly testing a software adapter), anything else is an exact adapter name.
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

var request = Environment.GetEnvironmentVariable("DOTNETGE_VULKAN_ADAPTER");
var adapter = request switch
{
    null or "" => adapters[0],
    "software" => adapters.FirstOrDefault(a => a.Kind == AdapterKind.Software),
    "hardware" => adapters.FirstOrDefault(a => a.Kind != AdapterKind.Software),
    _ => adapters.FirstOrDefault(a => a.Name == request),
};
if (adapter is null)
{
    Console.Error.WriteLine($"DOTNETGE_VULKAN_ADAPTER={request} matches no adapter. Adapters: {string.Join("; ", adapters.Select(a => $"{a.Name} ({a.Kind})"))}.");
    return 1;
}

Console.Out.WriteLine($"Vulkan adapter: {adapter.Name} ({adapter.Kind}).");
return RhiConformance.Run(args, () => request is null or "" ? new VulkanBackend() : new VulkanBackend(new VulkanBackendOptions { AdapterName = adapter.Name }), Console.Out);
