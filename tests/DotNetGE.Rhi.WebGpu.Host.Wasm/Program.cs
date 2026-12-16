using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using DotNetGE.Conformance.Rhi;
using DotNetGE.Rhi.WebGpu;

[assembly: SupportedOSPlatform("browser")]

// The RHI Conformance Suite against the browser WebGPU Backend, with the executor and the real GPUDevice behind it in JavaScript (main.mjs, page.mjs, worker.mjs).
// The Backend runs Synchronous: every Frame is flushed to the executor at EndFrame and a Case that reads waits for it, so a Case sees what the GPU produced.
var backends = new List<WebGpuBackend>();
var exit = RhiConformance.Run(
    args,
    () =>
    {
        var backend = new WebGpuBackend(new BrowserExecutor(), new WebGpuBackendOptions { Synchronous = true });
        backends.Add(backend);
        return backend;
    },
    Console.Out);

// The browser's own errors (a pipeline that would not compile, a validation error, a lost device) are not Device diagnostics, so the Cases do not see them.
// A Backend that reported one has not conformed whatever the Cases said.
var errors = 0;
foreach (var backend in backends)
{
    foreach (var message in backend.Errors)
    {
        errors++;
        Console.Error.WriteLine("browser error: " + message);
        var escaped = message.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
        Console.Out.WriteLine("{\"event\":\"error\",\"message\":\"browser error: " + escaped + "\"}");
    }
}

return exit != 0 || errors != 0 ? 1 : 0;
