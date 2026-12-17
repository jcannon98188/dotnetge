using System.Linq;
using DotNetGE.Content.Cases;
using DotNetGE.Rhi;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Graphics.Cases;

/// <summary>
/// What a loaded material says about how its textures are read (ADR 0023, ADR 0035): the occlusion texture and its strength, and the wrap modes of the glTF sampler each texture was named with, as the Device's
/// address modes. The model is baked by the Content Build and loaded through the Asset Service, as a Game does.
/// </summary>
public static class MaterialTextureCases
{
    private const string Path = "models/walls.gltf";

    private static BakedModels Walls()
    {
        var files = new MemoryFiles().AddPng("models/a.png", 4, 4, 1).AddPng("models/n.png", 4, 4, 2).AddPng("models/orm.png", 4, 4, 3).AddPng("models/e.png", 4, 4, 4);
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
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
        b.Mesh("Wrapped", GltfBuilder.Primitive(position, uv: uv, indices: indices, material: wrapped));
        b.Mesh("Bare", GltfBuilder.Primitive(position, uv: uv, indices: indices, material: bare));
        return BakedModels.Load(Path, b.ToGltf(), files);
    }

    [Case]
    public static void A_loaded_material_has_the_occlusion_texture_its_strength_and_the_wrap_modes_of_each_texture()
    {
        var models = Walls();

        var material = models.GetMaterial("Wrapped");

        Assert.NotNull(material.OcclusionTexture, "the occlusion texture is loaded");
        Assert.True(ReferenceEquals(material.OcclusionTexture, material.MetallicRoughnessTexture), "an ORM image is one texture read for both");
        Assert.True(material.OcclusionTexture!.Texture.Value != 0, "and it is on the Device");
        Assert.True(material.OcclusionTexture!.Texture.Value != material.NormalTexture!.Texture.Value);
        Assert.Equal(0.25f, material.OcclusionStrength);
        Assert.Equal(new TextureWrap(AddressMode.ClampToEdge, AddressMode.ClampToEdge), material.BaseColorWrap);
        Assert.Equal(new TextureWrap(AddressMode.MirrorRepeat, AddressMode.ClampToEdge), material.NormalWrap);
        Assert.Equal(new TextureWrap(AddressMode.Repeat, AddressMode.MirrorRepeat), material.MetallicRoughnessWrap);
        Assert.Equal(new TextureWrap(AddressMode.Repeat, AddressMode.MirrorRepeat), material.OcclusionWrap, "occlusion is read through the sampler of the texture it names");
        Assert.Equal(TextureWrap.Repeat, material.EmissiveWrap, "a texture with no sampler repeats");
    }

    [Case]
    public static void A_material_with_no_textures_has_no_occlusion_and_repeats_everywhere()
    {
        var models = Walls();

        var bare = models.GetMaterial("Bare");

        Assert.Null(bare.OcclusionTexture);
        Assert.Equal(1f, bare.OcclusionStrength);
        foreach (var wrap in new[] { bare.BaseColorWrap, bare.MetallicRoughnessWrap, bare.NormalWrap, bare.EmissiveWrap, bare.OcclusionWrap, MaterialAsset.Default.OcclusionWrap })
        {
            Assert.Equal(TextureWrap.Repeat, wrap);
        }

        Assert.Null(MaterialAsset.Default.OcclusionTexture);
        Assert.Equal(1f, MaterialAsset.Default.OcclusionStrength);
    }

    [Case]
    public static void The_wrap_modes_are_read_from_the_material_and_not_from_the_texture_so_two_materials_can_read_one_image_two_ways()
    {
        var files = new MemoryFiles().AddPng("models/tile.png", 4, 4, 7);
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var uv = b.Floats(GltfBuilder.QuadUvs, "VEC2");
        var image = b.ImageFile("tile.png");
        var clamped = b.Texture(image, b.Sampler("\"wrapS\":33071,\"wrapT\":33071"));
        var mirrored = b.Texture(image, b.Sampler("\"wrapS\":33648,\"wrapT\":33648"));
        var first = b.Material("Clamped", $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{clamped}}}}}");
        var second = b.Material("Mirrored", $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{mirrored}}}}}");
        var indices = b.Indices16(GltfBuilder.QuadIndices);
        b.Mesh("Quad", GltfBuilder.Primitive(position, uv: uv, indices: indices, material: first), GltfBuilder.Primitive(position, uv: uv, indices: indices, material: second));
        var models = BakedModels.Load("models/tile.gltf", b.ToGltf(), files);

        var a = models.GetMaterial("Clamped");
        var c = models.GetMaterial("Mirrored");

        Assert.True(ReferenceEquals(a.BaseColorTexture, c.BaseColorTexture), "the image is one loaded texture");
        Assert.Equal(new TextureWrap(AddressMode.ClampToEdge, AddressMode.ClampToEdge), a.BaseColorWrap);
        Assert.Equal(new TextureWrap(AddressMode.MirrorRepeat, AddressMode.MirrorRepeat), c.BaseColorWrap);
        Assert.Equal(2, new[] { a.BaseColorWrap, c.BaseColorWrap }.Distinct().Count());
    }
}
