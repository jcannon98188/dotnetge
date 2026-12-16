using System;
using System.Linq;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Content.Cases;
using DotNetGE.Rhi;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Testing.Cases;
using TextureUsage = DotNetGE.Rhi.TextureUsage;

namespace DotNetGE.Graphics.Cases;

/// <summary>
/// The runtime half of glTF models (ADR 0023): the loaders turn the baked mesh, material, texture and model Assets into Assets, upload the buffers and textures to the Device, and release them.
/// The models are the hand-written ones of <see cref="GltfBuilder"/>, so the expected numbers are the ones written into them.
/// </summary>
public static class MeshAssetCases
{
    private const string Path = "models/quad.gltf";

    private static BakedModels Load(byte[] model, MemoryFiles? files = null, TextureCompression? compression = null) =>
        BakedModels.Load(Path, model, files ?? new MemoryFiles(), compression);

    private static byte[] PaintedQuad(out MemoryFiles files)
    {
        files = new MemoryFiles().AddPng("models/albedo.png", 4, 4, 1).AddPng("models/normal.png", 4, 4, 2).AddPng("models/orm.png", 4, 4, 3).AddPng("models/glow.png", 8, 8, 4);
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var normal = b.Floats(GltfBuilder.QuadNormals, "VEC3");
        var uv = b.Floats(GltfBuilder.QuadUvs, "VEC2");
        var albedo = b.Texture(b.ImageFile("albedo.png"));
        var normalMap = b.Texture(b.ImageFile("normal.png"));
        var orm = b.Texture(b.ImageFile("orm.png"));
        var glow = b.Texture(b.ImageFile("glow.png"));
        var material = b.Material(
            "Painted",
            $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{albedo}}},\"metallicRoughnessTexture\":{{\"index\":{orm}}}}},\"normalTexture\":{{\"index\":{normalMap},\"scale\":0.5}},\"emissiveTexture\":{{\"index\":{glow}}},\"alphaMode\":\"MASK\",\"alphaCutoff\":0.25,\"doubleSided\":true");
        b.Mesh("Quad", GltfBuilder.Primitive(position, normal, uv, indices: b.Indices16(GltfBuilder.QuadIndices), material: material));
        return b.ToGltf();
    }

    [Case]
    public static void A_loaded_mesh_knows_its_counts_bounds_and_the_material_of_each_submesh()
    {
        var models = Load(GltfBuilder.Quad(out _).ToGltf());

        var mesh = models.GetMesh("Quad");

        Assert.Equal(4, mesh.VertexCount);
        Assert.Equal(6, mesh.IndexCount);
        Assert.Equal(IndexFormat.Uint16, mesh.IndexFormat);
        Assert.Equal(new Vector3(0, 0, 0), mesh.BoundsMin);
        Assert.Equal(new Vector3(1, 1, 0), mesh.BoundsMax);
        Assert.Equal(1, mesh.Submeshes.Count);
        Assert.Equal(0, mesh.Submeshes[0].FirstIndex);
        Assert.Equal(6, mesh.Submeshes[0].IndexCount);
        Assert.True(ReferenceEquals(models.GetMaterial("Copper"), mesh.Submeshes[0].Material), "the submesh should use the loaded material");
    }

    [Case]
    public static void A_loaded_material_carries_the_factors_the_model_gives_and_none_of_the_textures_it_lacks()
    {
        var models = Load(GltfBuilder.Quad(out _).ToGltf());

        var material = models.GetMaterial("Copper");

        Assert.Equal(new Vector4(1, 0.5f, 0.25f, 1), material.BaseColor);
        Assert.Equal(0.25f, material.Metallic);
        Assert.Equal(0.75f, material.Roughness);
        Assert.Equal(new Vector3(0, 0, 0.5f), material.Emissive);
        Assert.Equal(MaterialAlphaMode.Opaque, material.AlphaMode);
        Assert.Equal(false, material.DoubleSided);
        Assert.True(material.BaseColorTexture is null && material.MetallicRoughnessTexture is null && material.NormalTexture is null && material.EmissiveTexture is null, "the model has no textures");
    }

    [Case]
    public static void A_material_with_textures_holds_them_with_the_alpha_mode_and_the_normal_scale()
    {
        var models = Load(PaintedQuad(out var files), files);

        var material = models.GetMaterial("Painted");

        Assert.Equal(MaterialAlphaMode.Mask, material.AlphaMode);
        Assert.Equal(0.25f, material.AlphaCutoff);
        Assert.Equal(true, material.DoubleSided);
        Assert.Equal(0.5f, material.NormalScale);
        Assert.Equal(4, material.BaseColorTexture!.Width);
        Assert.Equal(4, material.MetallicRoughnessTexture!.Height);
        Assert.Equal(4, material.NormalTexture!.Width);
        Assert.Equal(8, material.EmissiveTexture!.Width);
        Assert.Equal(true, material.BaseColorTexture.IsSrgb);
        Assert.Equal(false, material.MetallicRoughnessTexture.IsSrgb);
        Assert.Equal(false, material.NormalTexture.IsSrgb);
        Assert.Equal(true, material.EmissiveTexture.IsSrgb);
    }

    [Case]
    public static void A_mesh_with_no_material_uses_the_default_material()
    {
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var normal = b.Floats(GltfBuilder.QuadNormals, "VEC3");
        b.Mesh("Quad", GltfBuilder.Primitive(position, normal, indices: b.Indices16(GltfBuilder.QuadIndices)));
        var models = Load(b.ToGltf());

        var material = models.GetMesh("Quad").Submeshes[0].Material;

        Assert.True(ReferenceEquals(MaterialAsset.Default, material), "the default material stands in for a missing one");
        Assert.Equal(Vector4.One, MaterialAsset.Default.BaseColor);
        Assert.Equal(1f, MaterialAsset.Default.Metallic);
        Assert.Equal(1f, MaterialAsset.Default.Roughness);
        Assert.Equal(Vector3.Zero, MaterialAsset.Default.Emissive);
        Assert.Equal(MaterialAlphaMode.Opaque, MaterialAsset.Default.AlphaMode);
    }

    [Case]
    public static void A_mesh_is_uploaded_as_one_vertex_buffer_and_one_index_buffer()
    {
        var models = Load(GltfBuilder.Quad(out _).ToGltf());
        var mesh = models.GetMesh("Quad");

        models.Device.EndFrame();
        var frame = models.Backend!.LastFrame;

        var buffers = frame.Of(Opcode.CreateBuffer);
        Assert.Equal(2, buffers.Count);
        var vertex = buffers.Single(b => ((BufferUsage)b.U32("usage")).HasFlag(BufferUsage.Vertex));
        var index = buffers.Single(b => ((BufferUsage)b.U32("usage")).HasFlag(BufferUsage.Index));
        Assert.Equal(4UL * MeshVertexLayout.Stride, vertex.U64("size"));
        Assert.Equal(12UL, index.U64("size"));
        Assert.Equal(2, frame.Of(Opcode.WriteBuffer).Count);
        Assert.True(mesh.VertexBuffer.Value != 0 && mesh.IndexBuffer.Value != 0, "the buffers exist once the mesh is loaded");
    }

    [Case]
    public static void A_texture_is_uploaded_with_every_mip_in_its_colour_space_and_a_repeating_trilinear_sampler()
    {
        var models = Load(PaintedQuad(out var files), files);
        var color = models.GetMaterial("Painted").BaseColorTexture!;
        var data = models.GetMaterial("Painted").NormalTexture!;

        models.Device.EndFrame();
        var frame = models.Backend!.LastFrame;

        Assert.Equal(3, color.MipLevels);
        var created = frame.Of(Opcode.CreateTexture);
        Assert.Equal(4, created.Count);
        Assert.Equal(2, created.Count(c => c.U32("format") == (uint)TextureFormat.Rgba8UnormSrgb));
        Assert.Equal(2, created.Count(c => c.U32("format") == (uint)TextureFormat.Rgba8Unorm));
        Assert.True(created.All(c => ((TextureUsage)c.U32("usage")).HasFlag(TextureUsage.TextureBinding | TextureUsage.CopyDst)), "textures are sampled and written");
        Assert.Equal(3 + 3 + 3 + 4, frame.Of(Opcode.WriteTexture).Count);
        Assert.Equal(false, data.IsSrgb);
        var samplers = frame.Of(Opcode.CreateSampler);
        Assert.Equal(4, samplers.Count);
        Assert.True(samplers.All(s => s.U32("addressModeU") == (uint)AddressMode.Repeat && s.U32("addressModeV") == (uint)AddressMode.Repeat), "glTF textures repeat");
        Assert.True(samplers.All(s => s.U32("magFilter") == (uint)FilterMode.Linear && s.U32("mipmapFilter") == (uint)FilterMode.Linear), "textures are filtered linearly");
    }

    [Case]
    public static void A_model_lists_where_its_scene_puts_each_mesh()
    {
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var normal = b.Floats(GltfBuilder.QuadNormals, "VEC3");
        b.Mesh("Quad", GltfBuilder.Primitive(position, normal, indices: b.Indices16(GltfBuilder.QuadIndices)));
        var left = b.Node("\"mesh\":0,\"translation\":[-2,0,0]");
        var right = b.Node("\"mesh\":0,\"translation\":[2,0,1],\"scale\":[2,2,2]");
        var scene = $"\"scenes\":[{{\"nodes\":[{left},{right}]}}],\"scene\":0";
        var models = Load(b.ToGltf(scene));

        var model = models.GetModel();

        Assert.Equal(2, model.Instances.Count);
        var quad = models.GetMesh("Quad");
        Assert.True(ReferenceEquals(quad, model.Instances[0].Mesh) && ReferenceEquals(quad, model.Instances[1].Mesh), "both instances place the one mesh");
        Assert.Equal(Matrix4x4.CreateTranslation(-2, 0, 0), model.Instances[0].World);
        Assert.Equal(Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(2, 0, 1), model.Instances[1].World);
        Assert.Equal(models.Mesh("Quad"), model.Instances[0].MeshRef);
    }

    [Case]
    public static void Unloading_a_model_destroys_its_buffers_textures_and_samplers()
    {
        var models = Load(PaintedQuad(out var files), files);
        models.Device.EndFrame();

        models.Assets.Unload(BakedModels.Everything);
        models.Settle();
        for (var i = 0; i < models.Device.FramesInFlight + 2; i++)
        {
            models.Device.EndFrame();
        }

        var frames = models.Backend!.Frames;
        Assert.Equal(2, frames.SelectMany(f => f.Of(Opcode.DestroyBuffer)).Count());
        Assert.Equal(4, frames.SelectMany(f => f.Of(Opcode.DestroyTexture)).Count());
        Assert.Equal(4, frames.SelectMany(f => f.Of(Opcode.DestroySampler)).Count());
    }

    [Case]
    public static void A_model_baked_for_block_compression_fails_to_load_and_says_the_RHI_cannot_take_it()
    {
        var models = Load(PaintedQuad(out var files), files, TextureCompression.BC);

        var status = models.Assets.GetStatus(AssetId.FromPath(Path, "images/0-color"));

        Assert.Equal(AssetState.Failed, status.State);
        Assert.True(status.Message.Contains("BC7", StringComparison.Ordinal), status.Message);
        Assert.Equal(AssetState.Failed, models.Assets.GetStatus(AssetId.FromPath(Path, "materials/Painted")).State);
    }
}
