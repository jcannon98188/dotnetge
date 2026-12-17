using System;
using System.Linq;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Graphics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Content.Cases;

/// <summary>
/// The parts of a glTF material that decide how a texture is read (ADR 0023, ADR 0035): the occlusion texture and its strength, and the wrap mode of the sampler each texture names. Each is baked into the
/// material, per texture slot, because a glTF texture is an image and a sampler, and two materials may read one image with different samplers.
/// </summary>
public static class GltfOcclusionAndWrapCases
{
    private const string Path = "models/quad.gltf";

    private const int Repeat = 10497;

    private const int Clamp = 33071;

    private const int Mirror = 33648;

    private static MaterialData BakeMaterial(byte[] model, MemoryFiles files, string name)
    {
        var request = GltfImportCases.Request(Path, model, files);
        request.Sets.Add(new AssetSetSource("all.set", Path + "\n"));
        return MaterialFormat.Read(GltfImportCases.BakedAsset(ContentBaker.Bake(request), Path, "materials/" + name));
    }

    [Case]
    public static void A_materials_occlusion_texture_bakes_into_its_own_slot_with_its_strength_and_the_orm_image_is_one_texture()
    {
        var files = new MemoryFiles().AddPng("models/orm.png", 4, 4, 3).AddPng("models/ao.png", 4, 4, 5);
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var uv = b.Floats(GltfBuilder.QuadUvs, "VEC2");
        var orm = b.Texture(b.ImageFile("orm.png"));
        var ao = b.Texture(b.ImageFile("ao.png"));
        var packed = b.Material("Packed", $"\"pbrMetallicRoughness\":{{\"metallicRoughnessTexture\":{{\"index\":{orm}}}}},\"occlusionTexture\":{{\"index\":{orm},\"strength\":0.4}}");
        var separate = b.Material("Separate", $"\"occlusionTexture\":{{\"index\":{ao}}}");
        var none = b.Material("None", "\"pbrMetallicRoughness\":{}");
        var indices = b.Indices16(GltfBuilder.QuadIndices);
        b.Mesh("Quad", GltfBuilder.Primitive(position, uv: uv, indices: indices, material: packed), GltfBuilder.Primitive(position, uv: uv, indices: indices, material: separate), GltfBuilder.Primitive(position, uv: uv, indices: indices, material: none));
        var model = b.ToGltf();

        var packedData = BakeMaterial(model, files, "Packed");
        var separateData = BakeMaterial(model, files, "Separate");
        var noneData = BakeMaterial(model, files, "None");

        var ormId = AssetId.FromPath(Path, "images/0-linear").Value;
        var aoId = AssetId.FromPath(Path, "images/1-linear").Value;
        Assert.Equal(5, MaterialSlots.Count);
        Assert.Equal(ormId, packedData.Textures[MaterialSlots.Occlusion], "an ORM image is read for occlusion as it is for roughness and metalness");
        Assert.Equal(ormId, packedData.Textures[MaterialSlots.MetallicRoughness], "and it is the one texture");
        Assert.Equal(0.4f, packedData.OcclusionStrength, "the strength is the model's");
        Assert.Equal(aoId, separateData.Textures[MaterialSlots.Occlusion], "an occlusion image of its own is another texture, baked as linear data");
        Assert.Equal(1f, separateData.OcclusionStrength, "the default strength is 1");
        Assert.Equal(0UL, noneData.Textures[MaterialSlots.Occlusion], "a material without occlusion has no occlusion texture");
        Assert.Equal(1f, noneData.OcclusionStrength);

        // The material depends on the occlusion texture, so loading it loads the texture and a Set that names the model holds it.
        var sources = GltfSources.Expand(Path, model, files);
        Assert.SequenceEqual(
            new[] { Path + "#images/1-linear" },
            sources.Single(s => s.Kind == "material" && s.Fragment == "materials/Separate").DataDependencies);
        Assert.SequenceEqual(
            new[] { Path + "#images/0-linear" },
            sources.Single(s => s.Kind == "material" && s.Fragment == "materials/Packed").DataDependencies.Distinct());
        Assert.True(sources.Any(s => s.Kind == "texture" && s.Fragment == "images/1-linear"), "the occlusion image is baked");
    }

    [Case]
    public static void An_image_read_for_occlusion_and_as_a_colour_cannot_be_baked_once_and_the_model_is_refused_with_the_reason()
    {
        var files = new MemoryFiles().AddPng("models/both.png", 4, 4, 2);
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var uv = b.Floats(GltfBuilder.QuadUvs, "VEC2");
        var both = b.Texture(b.ImageFile("both.png"));
        var material = b.Material("M", $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{both}}}}},\"occlusionTexture\":{{\"index\":{both}}}");
        b.Mesh("Quad", GltfBuilder.Primitive(position, uv: uv, indices: b.Indices16(GltfBuilder.QuadIndices), material: material));

        var exception = Assert.Throws<GltfException>(() => GltfSources.Expand(Path, b.ToGltf(), files));

        Assert.True(exception.Message.Contains("color") && exception.Message.Contains("linear") && exception.Message.Contains("'M'"), "the message names the two uses and the material: " + exception.Message);
    }

    [Case]
    public static void The_wrap_mode_of_each_axis_of_a_textures_sampler_bakes_into_the_slot_that_reads_it_and_an_unnamed_one_repeats()
    {
        var files = new MemoryFiles().AddPng("models/a.png", 4, 4, 1).AddPng("models/n.png", 4, 4, 2).AddPng("models/orm.png", 4, 4, 3).AddPng("models/e.png", 4, 4, 4);
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var uv = b.Floats(GltfBuilder.QuadUvs, "VEC2");
        var clampBoth = b.Sampler($"\"wrapS\":{Clamp},\"wrapT\":{Clamp}");
        var mirrorClamp = b.Sampler($"\"wrapS\":{Mirror},\"wrapT\":{Clamp}");
        var repeatMirror = b.Sampler($"\"wrapS\":{Repeat},\"wrapT\":{Mirror}");
        var filtersOnly = b.Sampler("\"magFilter\":9728,\"minFilter\":9728");
        var albedo = b.Texture(b.ImageFile("a.png"), clampBoth);
        var normal = b.Texture(b.ImageFile("n.png"), mirrorClamp);
        var orm = b.Texture(b.ImageFile("orm.png"), repeatMirror);
        var glow = b.Texture(b.ImageFile("e.png"));
        var material = b.Material(
            "Wrapped",
            $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{albedo}}},\"metallicRoughnessTexture\":{{\"index\":{orm}}}}},\"normalTexture\":{{\"index\":{normal}}},\"occlusionTexture\":{{\"index\":{orm}}},\"emissiveTexture\":{{\"index\":{glow}}}");
        var plainSampler = b.Texture(0, filtersOnly);
        var filtered = b.Material("Filtered", $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{plainSampler}}}}}");
        var indices = b.Indices16(GltfBuilder.QuadIndices);
        b.Mesh("Quad", GltfBuilder.Primitive(position, uv: uv, indices: indices, material: material), GltfBuilder.Primitive(position, uv: uv, indices: indices, material: filtered));
        var model = b.ToGltf();

        var data = BakeMaterial(model, files, "Wrapped");

        void AssertWrap(int slot, MaterialWrapKind u, MaterialWrapKind v, string what)
        {
            Assert.Equal(u, data.WrapU(slot), what + ", across");
            Assert.Equal(v, data.WrapV(slot), what + ", down");
        }

        AssertWrap(MaterialSlots.BaseColor, MaterialWrapKind.ClampToEdge, MaterialWrapKind.ClampToEdge, "the base colour clamps both ways");
        AssertWrap(MaterialSlots.Normal, MaterialWrapKind.MirroredRepeat, MaterialWrapKind.ClampToEdge, "the normal map mirrors across and clamps down");
        AssertWrap(MaterialSlots.MetallicRoughness, MaterialWrapKind.Repeat, MaterialWrapKind.MirroredRepeat, "roughness and metalness repeat across and mirror down");
        AssertWrap(MaterialSlots.Occlusion, MaterialWrapKind.Repeat, MaterialWrapKind.MirroredRepeat, "occlusion reads the same texture through the same sampler");
        AssertWrap(MaterialSlots.Emissive, MaterialWrapKind.Repeat, MaterialWrapKind.Repeat, "a texture with no sampler repeats");

        // Filters are not wrap modes: a sampler that only names filters leaves the wrap at its default.
        var filteredData = BakeMaterial(model, files, "Filtered");
        Assert.Equal(MaterialWrapKind.Repeat, filteredData.WrapU(MaterialSlots.BaseColor));
        Assert.Equal(MaterialWrapKind.Repeat, filteredData.WrapV(MaterialSlots.BaseColor));
    }

    [Case]
    public static void One_image_read_through_two_samplers_by_two_materials_is_one_texture_with_a_wrap_mode_in_each_material()
    {
        var files = new MemoryFiles().AddPng("models/tile.png", 4, 4, 7);
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var uv = b.Floats(GltfBuilder.QuadUvs, "VEC2");
        var image = b.ImageFile("tile.png");
        var clamped = b.Texture(image, b.Sampler($"\"wrapS\":{Clamp},\"wrapT\":{Clamp}"));
        var mirrored = b.Texture(image, b.Sampler($"\"wrapS\":{Mirror},\"wrapT\":{Mirror}"));
        var first = b.Material("Clamped", $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{clamped}}}}}");
        var second = b.Material("Mirrored", $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{mirrored}}}}}");
        var indices = b.Indices16(GltfBuilder.QuadIndices);
        b.Mesh("Quad", GltfBuilder.Primitive(position, uv: uv, indices: indices, material: first), GltfBuilder.Primitive(position, uv: uv, indices: indices, material: second));
        var model = b.ToGltf();

        var a = BakeMaterial(model, files, "Clamped");
        var c = BakeMaterial(model, files, "Mirrored");

        Assert.Equal(a.Textures[MaterialSlots.BaseColor], c.Textures[MaterialSlots.BaseColor], "the image is baked once");
        Assert.Equal(MaterialWrapKind.ClampToEdge, a.WrapU(MaterialSlots.BaseColor));
        Assert.Equal(MaterialWrapKind.MirroredRepeat, c.WrapU(MaterialSlots.BaseColor));
        Assert.Equal(1, GltfSources.Expand(Path, model, files).Count(s => s.Kind == "texture"), "one texture source serves both");
    }

    [Case]
    public static void A_wrap_mode_glTF_does_not_define_is_refused_with_the_texture_and_the_value()
    {
        var files = new MemoryFiles().AddPng("models/a.png", 4, 4, 1);
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var uv = b.Floats(GltfBuilder.QuadUvs, "VEC2");
        var sampler = b.Sampler("\"wrapS\":10497,\"wrapT\":12345");
        var texture = b.Texture(b.ImageFile("a.png"), sampler);
        var material = b.Material("M", $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{texture}}}}}");
        b.Mesh("Quad", GltfBuilder.Primitive(position, uv: uv, indices: b.Indices16(GltfBuilder.QuadIndices), material: material));
        var model = b.ToGltf();

        BakeException? refused = null;
        try
        {
            BakeMaterial(model, files, "M");
        }
        catch (BakeException exception)
        {
            refused = exception;
        }
        catch (GltfException exception)
        {
            var text = exception.Message;
            Assert.True(text.Contains("12345") && text.Contains("wrapT") && text.Contains("'M'"), "the message names the value, the axis and the material: " + text);
            return;
        }

        Assert.NotNull(refused, "the model was baked");
        var message = refused!.Message + " " + refused.InnerException?.Message + " " + string.Join(" ", refused.Diagnostics.Select(d => d.ToString()));
        Assert.True(message.Contains("12345") && message.Contains("wrapT"), "the message names the value and the axis: " + message);
    }
}
