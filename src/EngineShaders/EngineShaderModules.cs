using System;
using DotNetGE.Rhi;

namespace DotNetGE.EngineShaders;

/// <summary>
/// The engine's own shaders as modules a Backend consumes (ADR 0009). They were compiled when the engine was built from the WGSL the renderers carry, to SPIR-V for Vulkan and DXIL for Direct3D 12,
/// and the WGSL itself serves the browser Backend, so a Launcher needs no shader supplied by a Game: it asks for the module of the format its Device takes.
/// </summary>
[UnstableApi]
public static class EngineShaderModules
{
    /// <summary>The module of <paramref name="shader"/> in the shader format <paramref name="device"/> consumes (<see cref="Device.ShaderFormat"/>).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The Device consumes no format the engine ships.</exception>
    public static ShaderModuleDescriptor Get(EngineShader shader, Device device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return Get(shader, device.ShaderFormat);
    }

    /// <summary>The module of <paramref name="shader"/> in <paramref name="format"/>; its label is the shader's name.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="format"/> is not one the engine ships, or <paramref name="shader"/> is not an engine shader.</exception>
    public static ShaderModuleDescriptor Get(EngineShader shader, ShaderFormat format)
    {
        var code = format switch
        {
            ShaderFormat.SpirV => EngineShaderData.Spirv(shader),
            ShaderFormat.Dxil => EngineShaderData.Dxil(shader),
            ShaderFormat.Wgsl => EngineShaderData.Wgsl(shader),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "The engine ships its shaders as SPIR-V, DXIL and WGSL."),
        };
        if (code.IsEmpty)
        {
            throw new ArgumentOutOfRangeException(nameof(shader), shader, "The engine has no such shader.");
        }

        return new ShaderModuleDescriptor(format, code.ToArray(), shader.ToString());
    }
}
