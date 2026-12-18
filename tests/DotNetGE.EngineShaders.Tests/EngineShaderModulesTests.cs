using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.EngineShaders;
using DotNetGE.Gui.Renderer;
using DotNetGE.Particles;
using DotNetGE.Renderer2D;
using DotNetGE.Renderer3D;
using DotNetGE.Rhi;
using DotNetGE.Rhi.D3D12;
using DotNetGE.Rhi.Null;
using DotNetGE.Shaders.Compiler;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.EngineShaders.Tests;

/// <summary>
/// The engine's own shaders ship precompiled (ADR 0009): the build compiles the WGSL the renderers carry once, and a Launcher takes the module its Backend consumes from <see cref="EngineShaderModules"/>, with
/// no shader supplied by the Game. These tests hold the shipped modules to what the sources and the Shader Compiler make today, so a shader that was edited without the build running is a failure here.
/// </summary>
[TestClass]
public sealed class EngineShaderModulesTests
{
    /// <summary>Every engine shader, the WGSL its owner carries, and the entry points the Backends are asked for.</summary>
    private static readonly (EngineShader Shader, string Wgsl, string[] Entries)[] Shaders =
    [
        (EngineShader.Sprite, SpriteShader.Wgsl, [SpriteShader.VertexEntry, SpriteShader.FragmentEntry]),
        (EngineShader.LitSprite, LitSpriteShader.Wgsl, [LitSpriteShader.VertexEntry, LitSpriteShader.FragmentEntry]),
        (EngineShader.Pbr, PbrShader.Wgsl, [PbrShader.VertexEntry, PbrShader.FragmentEntry]),
        (EngineShader.PbrSkinned, PbrShader.SkinnedWgsl, [PbrShader.VertexEntry, PbrShader.FragmentEntry]),
        (EngineShader.Shadow, ShadowShader.Wgsl, [ShadowShader.VertexEntry, ShadowShader.MaskedVertexEntry, ShadowShader.MaskedFragmentEntry]),
        (EngineShader.ShadowSkinned, ShadowShader.SkinnedWgsl, [ShadowShader.VertexEntry, ShadowShader.MaskedVertexEntry, ShadowShader.MaskedFragmentEntry]),
        (EngineShader.Gui, GuiShader.Wgsl, [GuiShader.VertexEntry, GuiShader.FragmentEntry]),
        (EngineShader.ParticleKernel, ParticleKernel.Wgsl, [ParticleKernel.Entry]),
        (EngineShader.ParticleDraw, ParticleDrawShader.Wgsl, [ParticleDrawShader.VertexEntry, ParticleDrawShader.FragmentEntry]),
        (EngineShader.ToneMap, ToneMapShader.Wgsl, [ToneMapShader.VertexEntry, ToneMapShader.FragmentEntry]),
    ];

    public static IEnumerable<object[]> AllShaders => Shaders.Select(s => new object[] { s.Shader });

    private static (string Wgsl, string[] Entries) Source(EngineShader shader)
    {
        var found = Shaders.Single(s => s.Shader == shader);
        return (found.Wgsl, found.Entries);
    }

    [TestMethod]
    public void Every_engine_shader_is_known_to_these_tests()
    {
        CollectionAssert.AreEquivalent(Enum.GetValues<EngineShader>(), Shaders.Select(s => s.Shader).ToArray(), "a shader was added without a test of its modules");
    }

    [TestMethod]
    [DynamicData(nameof(AllShaders))]
    public void The_WGSL_module_is_the_source_the_renderer_carries(EngineShader shader)
    {
        var module = EngineShaderModules.Get(shader, ShaderFormat.Wgsl);

        Assert.AreEqual(ShaderFormat.Wgsl, module.Format);
        Assert.AreEqual(Source(shader).Wgsl, System.Text.Encoding.UTF8.GetString(module.Code.Span));
    }

    [TestMethod]
    [DynamicData(nameof(AllShaders))]
    public void The_SPIRV_module_is_what_the_Shader_Compiler_makes_of_the_source(EngineShader shader)
    {
        var module = EngineShaderModules.Get(shader, ShaderFormat.SpirV);

        Assert.AreEqual(ShaderFormat.SpirV, module.Format);
        var compiled = WgslCompiler.Compile(Source(shader).Wgsl);
        Assert.IsTrue(compiled.Succeeded, "the shader compiles");
        var emitted = SpirvBackend.Emit(compiled.Module!);
        Assert.IsTrue(emitted.Succeeded, "the shader lowers to SPIR-V");
        CollectionAssert.AreEqual(emitted.ToBytes()!, module.Code.ToArray(), "the shipped SPIR-V is stale: build the engine shaders again");
        Assert.AreEqual(0x07230203u, BitConverter.ToUInt32(module.Code.Span), "SPIR-V starts with its magic number");
    }

    [TestMethod]
    [DynamicData(nameof(AllShaders))]
    public void The_DXIL_module_has_a_signed_container_for_each_entry_point(EngineShader shader)
    {
        var module = EngineShaderModules.Get(shader, ShaderFormat.Dxil);

        Assert.AreEqual(ShaderFormat.Dxil, module.Format);
        Assert.IsTrue(DxilModule.TryUnpack(module.Code.Span, out var entries, out var error), error);
        CollectionAssert.AreEquivalent(Source(shader).Entries, entries.Keys.ToArray());
        foreach (var (name, container) in entries)
        {
            CollectionAssert.AreEqual("DXBC"u8.ToArray(), container.AsSpan(0, 4).ToArray(), $"{name} is a DXIL container");
        }
    }

    [TestMethod]
    public void A_module_is_asked_for_by_the_format_of_the_Device()
    {
        var device = DeviceFactory.Create(new NullBackend(new NullBackendOptions { ShaderFormat = ShaderFormat.SpirV }));

        var module = EngineShaderModules.Get(EngineShader.Sprite, device);

        Assert.AreEqual(ShaderFormat.SpirV, module.Format);
        Assert.AreEqual("Sprite", module.Label);
    }

    [TestMethod]
    public void A_format_no_Backend_takes_is_refused()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => EngineShaderModules.Get(EngineShader.Sprite, ShaderFormat.Undefined));
    }
}
