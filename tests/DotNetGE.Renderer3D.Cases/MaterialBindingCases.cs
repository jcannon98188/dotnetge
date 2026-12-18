using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using DotNetGE.Content.Cases;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Rhi;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Rhi.Null;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Renderer3D.Cases;

/// <summary>
/// How the 3D Renderer binds a material's textures (ADR 0023, ADR 0036), read from the Command Stream on the null Backend: the occlusion texture beside the other four, and one sampler for each texture made with
/// the wrap modes its material names. Whether the shader then reads them right is the image Cases' business.
/// </summary>
public static class MaterialBindingCases
{
    private const int MaterialSize = 64;
    private const uint BindingOcclusionTexture = 5;
    private const uint BindingFirstSampler = 6;
    private const uint EntryTexture = 2;
    private const uint EntrySampler = 3;

    // The RHI's address modes, which the stream carries as numbers.
    private const uint Clamp = (uint)AddressMode.ClampToEdge;
    private const uint Repeat = (uint)AddressMode.Repeat;
    private const uint Mirror = (uint)AddressMode.MirrorRepeat;

    private static BakedModels Walls()
    {
        var files = new MemoryFiles().AddPng("models/a.png", 4, 4, 1).AddPng("models/n.png", 4, 4, 2).AddPng("models/orm.png", 4, 4, 3).AddPng("models/e.png", 4, 4, 4);
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var normals = b.Floats(GltfBuilder.QuadNormals, "VEC3");
        var uv = b.Floats(GltfBuilder.QuadUvs, "VEC2");
        var clamp = b.Sampler("\"wrapS\":33071,\"wrapT\":33071");
        var mirrorClamp = b.Sampler("\"wrapS\":33648,\"wrapT\":33071");
        var repeatMirror = b.Sampler("\"wrapS\":10497,\"wrapT\":33648");
        var albedo = b.Texture(b.ImageFile("a.png"), clamp);
        var normal = b.Texture(b.ImageFile("n.png"), mirrorClamp);
        var orm = b.Texture(b.ImageFile("orm.png"), repeatMirror);
        var glow = b.Texture(b.ImageFile("e.png"));
        var wrapped = b.Material(
            "Wrapped",
            $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{albedo}}},\"metallicRoughnessTexture\":{{\"index\":{orm}}}}},\"normalTexture\":{{\"index\":{normal}}},\"occlusionTexture\":{{\"index\":{orm},\"strength\":0.25}},\"emissiveTexture\":{{\"index\":{glow}}}");
        var bare = b.Material("Bare", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[1,0,0,1]}");
        var indices = b.Indices16(GltfBuilder.QuadIndices);
        b.Mesh("Wrapped", GltfBuilder.Primitive(position, normals, uv: uv, indices: indices, material: wrapped));
        b.Mesh("Bare", GltfBuilder.Primitive(position, normals, uv: uv, indices: indices, material: bare));
        return BakedModels.Load("models/walls.gltf", b.ToGltf(), files);
    }

    private static MeshCandidate[] Draws(BakedModels models, params string[] meshes) =>
        meshes.Select((name, i) => Fixtures.Candidate(models, name, (ulong)(i + 1), -0.5f, -0.5f, -5 - i)).ToArray();

    private static float[] Floats(DecodedCommand write) => MemoryMarshal.Cast<byte, float>(write.Bytes("data")).ToArray();

    /// <summary>A bind group's entries as binding to (kind, handle).</summary>
    private static Dictionary<uint, (uint Kind, ulong Handle)> Entries(DecodedCommand group)
    {
        var raw = group.U64Array("entries").ToArray();
        var entries = new Dictionary<uint, (uint, ulong)>();
        for (var i = 0; i < raw.Length; i += 5)
        {
            entries[(uint)raw[i]] = ((uint)raw[i + 1], raw[i + 2]);
        }

        return entries;
    }

    private static DecodedCommand MaterialGroup(RecordedFrame frame) =>
        frame.Of(Opcode.CreateBindGroup).Single(g => Entries(g).ContainsKey(BindingFirstSampler));

    /// <summary>The address modes each sampler any frame made was made with: the default one is made with the renderer, before the first frame it draws.</summary>
    private static Dictionary<ulong, (uint U, uint V)> Samplers(Stage stage) =>
        stage.Models.Backend!.Frames.SelectMany(f => f.Of(Opcode.CreateSampler)).ToDictionary(s => s.U64("sampler"), s => (s.U32("addressModeU"), s.U32("addressModeV")));

    [Case]
    public static void A_material_binds_its_occlusion_texture_and_reads_each_texture_through_a_sampler_with_the_wrap_modes_it_names()
    {
        var stage = Stage.Create(Walls());
        var material = stage.Models.GetMaterial("Wrapped");

        var (frame, _) = stage.Draw([Fixtures.Input(Fixtures.Looking())], Draws(stage.Models, "Wrapped"));

        var entries = Entries(MaterialGroup(frame));
        Assert.Equal(11, entries.Count, "the factors, five textures and five samplers");
        Assert.Equal((EntryTexture, material.OcclusionTexture!.Texture.Value), entries[BindingOcclusionTexture], "the occlusion texture is bound beside the other four");
        Assert.Equal(entries[2], entries[BindingOcclusionTexture], "an ORM image is one texture bound for roughness and for occlusion");
        var samplers = Samplers(stage);
        (uint U, uint V) Wrap(uint binding)
        {
            var (kind, handle) = entries[binding];
            Assert.Equal(EntrySampler, kind, $"binding {binding} is a sampler");
            return samplers[handle];
        }

        Assert.Equal((Clamp, Clamp), Wrap(6), "base colour");
        Assert.Equal((Repeat, Mirror), Wrap(7), "roughness and metalness");
        Assert.Equal((Mirror, Clamp), Wrap(8), "normal");
        Assert.Equal((Repeat, Repeat), Wrap(9), "emissive, a texture with no sampler");
        Assert.Equal((Repeat, Mirror), Wrap(10), "occlusion reads through the sampler of its texture");
        Assert.Equal(entries[7].Handle, entries[10].Handle, "textures with the same wrap modes share one sampler");
    }

    [Case]
    public static void The_material_constants_carry_the_occlusion_strength_and_the_occlusion_flag_only_for_a_material_with_an_occlusion_texture()
    {
        var stage = Stage.Create(Walls());
        var cameras = new[] { Fixtures.Input(Fixtures.Looking()) };

        var (wrapped, _) = stage.Draw(cameras, Draws(stage.Models, "Wrapped"));
        var (bare, _) = stage.Draw(cameras, Draws(stage.Models, "Bare"));

        var withTexture = Floats(wrapped.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == MaterialSize));
        var without = Floats(bare.Of(Opcode.WriteBuffer).Single(w => w.Bytes("data").Length == MaterialSize));
        Assert.Equal(0.25f, withTexture[12], "the strength is the fourth vector's x");
        Assert.Equal(1u | 2u | 4u | 8u | 128u, (uint)withTexture[11], "all four of the other textures and the occlusion one are flagged");
        Assert.Equal(1f, without[12], "a material that does not name a strength has the default one");
        Assert.Equal(0u, (uint)without[11], "no textures, no flags: the occlusion one is not flagged by default");
    }

    [Case]
    public static void A_sampler_is_made_once_for_each_pair_of_wrap_modes_a_material_asks_for_kept_between_frames_and_destroyed_with_the_renderer()
    {
        var stage = Stage.Create(Walls());
        var cameras = new[] { Fixtures.Input(Fixtures.Looking()) };
        var meshes = Draws(stage.Models, "Wrapped", "Bare");

        var (first, _) = stage.Draw(cameras, meshes);
        var (second, _) = stage.Draw(cameras, meshes);

        // Clamp-clamp, repeat-mirror and mirror-clamp are the wrapped material's; repeat-repeat is the default one and serves the bare material and the emissive texture.
        Assert.Equal(4, stage.CountSinceStart(Opcode.CreateSampler), "four distinct pairs of wrap modes, and ten texture bindings read through them");
        Assert.Equal(0, second.Of(Opcode.CreateSampler).Count, "the samplers are kept");
        Assert.True(first.Of(Opcode.CreateSampler).Count < 4, "the default sampler was made with the renderer, before the first frame");

        stage.Renderer.Dispose();
        stage.Pool.Dispose();
        stage.Drain();
        Assert.Equal(4, stage.CountSinceStart(Opcode.DestroySampler), "every sampler is destroyed with the renderer");
    }
}
