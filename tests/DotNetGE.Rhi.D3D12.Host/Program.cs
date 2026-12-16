using System;
using DotNetGE.Conformance.Rhi;
using DotNetGE.Rhi.D3D12;

// Without a Direct3D 12 adapter the Backend cannot run: skip gracefully (the Cases that need no Backend still run), unless CI demands one.
var adapters = new D3D12AdapterSource().EnumerateAdapters();
if (adapters.Count == 0)
{
    if (Environment.GetEnvironmentVariable("DOTNETGE_REQUIRE_D3D12") == "1")
    {
        Console.Error.WriteLine("DOTNETGE_REQUIRE_D3D12=1 but no Direct3D 12 adapter (feature level 11_0) was found.");
        return 1;
    }

    Console.Out.WriteLine("No Direct3D 12 adapter found: running only the Cases that need no Backend.");
    return RhiConformance.RunWithoutBackend(args, Console.Out);
}

foreach (var adapter in adapters)
{
    Console.Out.WriteLine($"Direct3D 12 adapter: {adapter.Name} ({adapter.Kind}).");
}

return RhiConformance.Run(args, () => new D3D12Backend(), Console.Out);
