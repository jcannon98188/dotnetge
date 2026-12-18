using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Graphics;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Content.Cases;

/// <summary>
/// Importing glTF 2.0 (ADR 0023): the meshes, materials and textures of a model become sub-assets of its file, baked into interleaved vertices with generated tangents, engine PBR materials and
/// textures. The expected numbers are worked out from the models in <see cref="GltfBuilder"/>, not read back from the importer.
/// </summary>
public static class GltfImportCases
{
    private const string Path = "models/quad.gltf";

    internal static BakeRequest Request(string path, byte[] model, MemoryFiles files, TextureCompression? compression = null)
    {
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0", TextureCompression = compression ?? TextureCompression.None };
        foreach (var source in GltfSources.Expand(path, model, files))
        {
            request.Sources.Add(source);
        }

        request.Importers.Add(new ModelImporter());
        request.Importers.Add(new MeshImporter(files));
        request.Importers.Add(new MaterialImporter());
        request.Importers.Add(new TextureImporter(GltfSources.TextureSettings));
        return request;
    }

    internal static byte[] BakedAsset(BakeResult baked, string path, string? fragment)
    {
        var area = Harness.AreaOf(baked);
        var service = new AssetService(area);
        service.RegisterLoader(new BlobLoader("model"));
        service.RegisterLoader(new BlobLoader("mesh"));
        service.RegisterLoader(new BlobLoader("material"));
        service.RegisterLoader(new BlobLoader("texture"));
        service.Mount();
        var reference = new AssetRef<Blob>(AssetId.FromPath(path, fragment));
        service.Load(reference);
        Harness.Settle(service);
        Assert.True(service.TryGet(reference, out var blob), $"the asset {path}#{fragment} did not load");
        return blob!.Data;
    }

    private static MeshData BakeMesh(string path, byte[] model, MemoryFiles files, string fragment)
    {
        var request = Request(path, model, files);
        request.Sets.Add(new AssetSetSource("all.set", path + "#" + fragment + "\n"));
        return MeshFormat.Read(BakedAsset(ContentBaker.Bake(request), path, fragment));
    }

    private static float F(MeshData mesh, int vertex, int offset, int component) => BitConverter.ToSingle(mesh.Vertices, (vertex * MeshVertexLayout.Stride) + offset + (component * 4));

    private static int Index(MeshData mesh, int at) => mesh.WideIndices ? (int)BitConverter.ToUInt32(mesh.Indices, at * 4) : BitConverter.ToUInt16(mesh.Indices, at * 2);

    [Case]
    public static void A_mesh_bakes_to_interleaved_vertices_with_its_normals_uvs_and_generated_tangents()
    {
        var model = GltfBuilder.Quad(out _).ToGltf();

        var mesh = BakeMesh(Path, model, new MemoryFiles(), "meshes/Quad");

        Assert.Equal(4, mesh.VertexCount);
        Assert.Equal(48, MeshVertexLayout.Stride);
        Assert.Equal(false, mesh.WideIndices);
        Assert.SequenceEqual(new[] { 0, 1, 2, 0, 2, 3 }, Enumerable.Range(0, 6).Select(i => Index(mesh, i)));
        for (var v = 0; v < 4; v++)
        {
            Assert.SequenceEqual(GltfBuilder.QuadPositions.Skip(v * 3).Take(3), Enumerable.Range(0, 3).Select(c => F(mesh, v, MeshVertexLayout.PositionOffset, c)));
            Assert.SequenceEqual(new[] { 0f, 0f, 1f }, Enumerable.Range(0, 3).Select(c => F(mesh, v, MeshVertexLayout.NormalOffset, c)));
            Assert.SequenceEqual(GltfBuilder.QuadUvs.Skip(v * 2).Take(2), Enumerable.Range(0, 2).Select(c => F(mesh, v, MeshVertexLayout.UvOffset, c)));

            // U grows along +X and the image's V grows downward, so the tangent is +X and the bitangent cross(N, T) = +Y points up the image, as a normal map's green channel does.
            Assert.SequenceEqual(new[] { 1f, 0f, 0f, 1f }, Enumerable.Range(0, 4).Select(c => F(mesh, v, MeshVertexLayout.TangentOffset, c)));
        }

        Assert.SequenceEqual(new[] { 0f, 0f, 0f, 1f, 1f, 0f }, mesh.Bounds);
    }

    [Case]
    public static void A_mesh_primitive_refers_to_its_material_by_asset_id_and_depends_on_it()
    {
        var model = GltfBuilder.Quad(out _).ToGltf();
        var sources = GltfSources.Expand(Path, model, new MemoryFiles());

        var meshSource = sources.Single(s => s.Kind == "mesh");
        Assert.Equal("meshes/Quad", meshSource.Fragment);
        Assert.SequenceEqual(new[] { Path + "#materials/Copper" }, meshSource.DataDependencies);
        Assert.SequenceEqual(new[] { "material", "mesh", "model" }, sources.Select(s => s.Kind).OrderBy(k => k, StringComparer.Ordinal));

        var mesh = BakeMesh(Path, model, new MemoryFiles(), "meshes/Quad");
        Assert.Equal(1, mesh.Submeshes.Count);
        Assert.Equal(0, mesh.Submeshes[0].FirstIndex);
        Assert.Equal(6, mesh.Submeshes[0].IndexCount);
        Assert.Equal(AssetId.FromPath(Path, "materials/Copper").Value, mesh.Submeshes[0].Material);
    }

    [Case]
    public static void A_material_bakes_to_the_engine_pbr_factors()
    {
        var model = GltfBuilder.Quad(out _).ToGltf();
        var request = Request(Path, model, new MemoryFiles());
        request.Sets.Add(new AssetSetSource("all.set", Path + "#materials/Copper\n"));

        var material = MaterialFormat.Read(BakedAsset(ContentBaker.Bake(request), Path, "materials/Copper"));

        Assert.SequenceEqual(new[] { 1f, 0.5f, 0.25f, 1f }, material.BaseColor);
        Assert.Equal(0.25f, material.Metallic);
        Assert.Equal(0.75f, material.Roughness);
        Assert.SequenceEqual(new[] { 0f, 0f, 0.5f }, material.Emissive);
        Assert.Equal(MaterialAlphaKind.Opaque, material.AlphaMode);
        Assert.Equal(false, material.DoubleSided);
        Assert.Equal(1f, material.NormalScale);
        Assert.SequenceEqual(new ulong[] { 0, 0, 0, 0, 0 },material.Textures);
    }

    [Case]
    public static void A_material_without_the_pbr_block_has_the_glTF_defaults_and_the_alpha_and_side_settings_are_read()
    {
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var plain = b.Material("Plain", "\"name2\":0");
        var masked = b.Material("Cutout", "\"alphaMode\":\"MASK\",\"alphaCutoff\":0.25,\"doubleSided\":true,\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.1,0.2,0.3,0.4]}");
        var blended = b.Material("Glass", "\"alphaMode\":\"BLEND\",\"normalTexture\":null");
        var tri = b.Indices16([0, 1, 2]);
        b.Mesh("Quad", GltfBuilder.Primitive(position, indices: tri, material: plain), GltfBuilder.Primitive(position, indices: tri, material: masked), GltfBuilder.Primitive(position, indices: tri, material: blended));
        var model = b.ToGltf();
        var request = Request(Path, model, new MemoryFiles());
        request.Sets.Add(new AssetSetSource("all.set", Path + "#materials/Plain\n" + Path + "#materials/Cutout\n" + Path + "#materials/Glass\n"));
        var baked = ContentBaker.Bake(request);

        var plainData = MaterialFormat.Read(BakedAsset(baked, Path, "materials/Plain"));
        Assert.SequenceEqual(new[] { 1f, 1f, 1f, 1f }, plainData.BaseColor);
        Assert.Equal(1f, plainData.Metallic);
        Assert.Equal(1f, plainData.Roughness);
        Assert.SequenceEqual(new[] { 0f, 0f, 0f }, plainData.Emissive);
        Assert.Equal(0.5f, plainData.AlphaCutoff);

        var maskedData = MaterialFormat.Read(BakedAsset(baked, Path, "materials/Cutout"));
        Assert.Equal(MaterialAlphaKind.Mask, maskedData.AlphaMode);
        Assert.Equal(0.25f, maskedData.AlphaCutoff);
        Assert.Equal(true, maskedData.DoubleSided);
        Assert.SequenceEqual(new[] { 0.1f, 0.2f, 0.3f, 0.4f }, maskedData.BaseColor);

        Assert.Equal(MaterialAlphaKind.Blend, MaterialFormat.Read(BakedAsset(baked, Path, "materials/Glass")).AlphaMode);
    }

    [Case]
    public static void A_glb_bakes_to_the_same_bytes_as_the_gltf_it_was_made_from()
    {
        var gltf = BakeMesh(Path, GltfBuilder.Quad(out _).ToGltf(), new MemoryFiles(), "meshes/Quad");
        var glb = BakeMesh("models/quad.glb", GltfBuilder.Quad(out _).ToGlb(), new MemoryFiles(), "meshes/Quad");

        // The two models are at different paths, so the Asset Id of the material they name differs; everything else is the same bytes.
        Assert.SequenceEqual(gltf.Vertices, glb.Vertices);
        Assert.SequenceEqual(gltf.Indices, glb.Indices);
        Assert.SequenceEqual(gltf.Bounds, glb.Bounds);
        Assert.Equal(gltf.Submeshes[0].IndexCount, glb.Submeshes[0].IndexCount);
        Assert.Equal(AssetId.FromPath("models/quad.glb", "materials/Copper").Value, glb.Submeshes[0].Material);
    }

    [Case]
    public static void A_model_bakes_to_the_same_bytes_every_time()
    {
        var model = GltfBuilder.Quad(out _).ToGltf();
        var request = Request(Path, model, new MemoryFiles());
        request.Sets.Add(new AssetSetSource("all.set", Path + "\n"));

        var first = ContentBaker.Bake(request);
        var second = ContentBaker.Bake(Request(Path, model, new MemoryFiles()).WithSets("all.set", Path + "\n"));

        Assert.Equal(first.BuildId, second.BuildId);
        Assert.SequenceEqual(first.PackNames, second.PackNames);
        foreach (var name in first.PackNames)
        {
            Assert.SequenceEqual(first.Files[name], second.Files[name]);
        }
    }

    [Case]
    public static void A_model_places_its_meshes_where_its_scene_graph_puts_them()
    {
        var b = GltfBuilder.Quad(out var mesh);
        b.Node($"\"mesh\":{mesh},\"translation\":[1,2,3],\"children\":[1]");
        b.Node($"\"mesh\":{mesh},\"translation\":[1,0,0],\"scale\":[2,2,2]");
        b.Node($"\"mesh\":{mesh},\"rotation\":[0,0.70710678,0,0.70710678]");
        b.Node("\"name\":\"unused\"");
        var request = Request(Path, b.ToGltf("\"scenes\":[{\"nodes\":[0,2]}]"), new MemoryFiles());
        request.Sets.Add(new AssetSetSource("all.set", Path + "\n"));

        var model = ModelFormat.Read(BakedAsset(ContentBaker.Bake(request), Path, null));

        var quad = AssetId.FromPath(Path, "meshes/Quad").Value;
        Assert.Equal(3, model.Instances.Count);
        Assert.SequenceEqual(new[] { quad, quad, quad }, model.Instances.Select(i => i.Mesh));

        // Row-vector matrices: a point is scaled and turned by its own node, then carried by each parent, so the child's offset adds to the parent's.
        Assert.SequenceEqual(new[] { 1f, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 1, 2, 3, 1 }, model.Instances[0].World);
        Assert.SequenceEqual(new[] { 2f, 0, 0, 0, 0, 2, 0, 0, 0, 0, 2, 0, 2, 2, 3, 1 }, model.Instances[1].World);

        // A quarter turn about +Y takes +X to -Z (right-handed, Y up): the first row of the matrix is where +X goes.
        var turned = model.Instances[2].World;
        Assert.True(Math.Abs(turned[0]) < 1e-6 && Math.Abs(turned[1]) < 1e-6 && Math.Abs(turned[2] + 1) < 1e-6, $"+X went to ({turned[0]}, {turned[1]}, {turned[2]})");
        Assert.True(Math.Abs(turned[8] - 1) < 1e-6 && Math.Abs(turned[10]) < 1e-6, $"+Z went to ({turned[8]}, {turned[9]}, {turned[10]})");
    }

    [Case]
    public static void A_set_naming_the_model_holds_its_meshes_materials_and_textures()
    {
        var files = new MemoryFiles().AddPng("models/albedo.png", 4, 4, 1);
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var uv = b.Floats(GltfBuilder.QuadUvs, "VEC2");
        var texture = b.Texture(b.ImageFile("albedo.png"));
        var material = b.Material("Painted", $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{texture}}}}}");
        b.Mesh("Quad", GltfBuilder.Primitive(position, uv: uv, indices: b.Indices16(GltfBuilder.QuadIndices), material: material));
        var request = Request(Path, b.ToGltf(), files);
        request.Sets.Add(new AssetSetSource("all.set", Path + "\n"));

        var baked = ContentBaker.Bake(request);

        Assert.SequenceEqual(
            new[] { Path, Path + "#images/0-color", Path + "#materials/Painted", Path + "#meshes/Quad" }.OrderBy(p => p, StringComparer.Ordinal),
            baked.SetMembers["all.set"].OrderBy(p => p, StringComparer.Ordinal));
    }

    [Case]
    public static void Textures_are_sub_assets_baked_by_what_the_material_uses_them_for()
    {
        var files = new MemoryFiles().AddPng("models/albedo.png", 4, 4, 1).AddPng("models/normal.png", 4, 4, 2).AddPng("models/orm.png", 4, 4, 3).AddPng("models/glow.png", 4, 4, 4);
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var uv = b.Floats(GltfBuilder.QuadUvs, "VEC2");
        var albedo = b.Texture(b.ImageFile("albedo.png"));
        var normal = b.Texture(b.ImageFile("normal.png"));
        var orm = b.Texture(b.ImageFile("orm.png"));
        var glow = b.Texture(b.ImageFile("glow.png"));
        var material = b.Material(
            "Painted",
            $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{albedo}}},\"metallicRoughnessTexture\":{{\"index\":{orm}}}}},\"normalTexture\":{{\"index\":{normal},\"scale\":0.5}},\"emissiveTexture\":{{\"index\":{glow}}}");
        b.Mesh("Quad", GltfBuilder.Primitive(position, uv: uv, indices: b.Indices16(GltfBuilder.QuadIndices), material: material));
        var model = b.ToGltf();

        var sources = GltfSources.Expand(Path, model, files);
        var textures = sources.Where(s => s.Kind == "texture").ToArray();
        Assert.SequenceEqual(
            new[] { "images/0-color", "images/1-normal", "images/2-linear", "images/3-color" },
            textures.Select(t => t.Fragment!).OrderBy(f => f, StringComparer.Ordinal));
        Assert.SequenceEqual(files.Read("models/normal.png")!, textures.Single(t => t.Fragment == "images/1-normal").Source);

        var request = Request(Path, model, files);
        request.Sets.Add(new AssetSetSource("all.set", Path + "\n"));
        var baked = ContentBaker.Bake(request);
        var material0 = MaterialFormat.Read(BakedAsset(baked, Path, "materials/Painted"));
        Assert.SequenceEqual(
            new[]
            {
                AssetId.FromPath(Path, "images/0-color").Value,
                AssetId.FromPath(Path, "images/2-linear").Value,
                AssetId.FromPath(Path, "images/1-normal").Value,
                AssetId.FromPath(Path, "images/3-color").Value,
                0UL,
            },
            material0.Textures);
        Assert.Equal(0.5f, material0.NormalScale);

        // Colour is sRGB, and the data textures are not: the same flag the sprite pages carry.
        Assert.Equal(true, IsSrgb(BakedAsset(baked, Path, "images/0-color")));
        Assert.Equal(false, IsSrgb(BakedAsset(baked, Path, "images/1-normal")));
        Assert.Equal(false, IsSrgb(BakedAsset(baked, Path, "images/2-linear")));
        Assert.Equal(true, IsSrgb(BakedAsset(baked, Path, "images/3-color")));
    }

    private static bool IsSrgb(byte[] texture) => (texture[7] & 1) != 0;

    [Case]
    public static void Texture_settings_follow_the_fragment_and_leave_other_textures_alone()
    {
        var files = new MemoryFiles().AddPng("models/n.png", 4, 4, 1);
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var uv = b.Floats(GltfBuilder.QuadUvs, "VEC2");
        var normal = b.Texture(b.ImageFile("n.png"));
        var material = b.Material("M", $"\"normalTexture\":{{\"index\":{normal}}}");
        b.Mesh("Quad", GltfBuilder.Primitive(position, uv: uv, indices: b.Indices16(GltfBuilder.QuadIndices), material: material));
        var request = Request(Path, b.ToGltf(), files, TextureCompression.BC);
        request.Sets.Add(new AssetSetSource("all.set", Path + "\n"));

        var texture = BakedAsset(ContentBaker.Bake(request), Path, "images/0-normal");

        // Under block compression a normal map is BC5 (two channels), and the shader rebuilds Z.
        Assert.Equal(2, texture[6]);
    }

    [Case]
    public static void A_model_with_no_normals_gets_flat_normals_and_one_vertex_per_triangle_corner()
    {
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var indices = b.Indices16(GltfBuilder.QuadIndices);
        b.Mesh("Quad", GltfBuilder.Primitive(position, indices: indices));

        var mesh = BakeMesh(Path, b.ToGltf(), new MemoryFiles(), "meshes/Quad");

        Assert.Equal(6, mesh.VertexCount);
        Assert.SequenceEqual(new[] { 0, 1, 2, 3, 4, 5 }, Enumerable.Range(0, 6).Select(i => Index(mesh, i)));
        for (var v = 0; v < 6; v++)
        {
            Assert.SequenceEqual(new[] { 0f, 0f, 1f }, Enumerable.Range(0, 3).Select(c => F(mesh, v, MeshVertexLayout.NormalOffset, c)));
            Assert.SequenceEqual(new[] { 0f, 0f }, Enumerable.Range(0, 2).Select(c => F(mesh, v, MeshVertexLayout.UvOffset, c)));
        }

        // The sixth vertex is the quad's fourth corner, (0, 1, 0).
        Assert.SequenceEqual(new[] { 0f, 1f, 0f }, Enumerable.Range(0, 3).Select(c => F(mesh, 5, MeshVertexLayout.PositionOffset, c)));
    }

    [Case]
    public static void Without_texture_coordinates_the_tangent_is_any_unit_direction_across_the_normal()
    {
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var normal = b.Floats(GltfBuilder.QuadNormals, "VEC3");
        var indices = b.Indices16(GltfBuilder.QuadIndices);
        b.Mesh("Quad", GltfBuilder.Primitive(position, normal, indices: indices));

        var mesh = BakeMesh(Path, b.ToGltf(), new MemoryFiles(), "meshes/Quad");

        for (var v = 0; v < mesh.VertexCount; v++)
        {
            var t = Enumerable.Range(0, 3).Select(c => F(mesh, v, MeshVertexLayout.TangentOffset, c)).ToArray();
            var length = Math.Sqrt((t[0] * t[0]) + (t[1] * t[1]) + (t[2] * t[2]));
            Assert.True(Math.Abs(length - 1) < 1e-6, $"the tangent of vertex {v} has length {length}");
            Assert.True(Math.Abs(t[2]) < 1e-6, $"the tangent of vertex {v} leans along the normal: {t[2]}");
            Assert.Equal(1f, F(mesh, v, MeshVertexLayout.TangentOffset, 3));
        }
    }

    [Case]
    public static void A_tangent_the_model_gives_is_kept()
    {
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var normal = b.Floats(GltfBuilder.QuadNormals, "VEC3");
        var uv = b.Floats(GltfBuilder.QuadUvs, "VEC2");
        var tangent = b.Floats([0, 1, 0, -1, 0, 1, 0, -1, 0, 1, 0, -1, 0, 1, 0, -1], "VEC4");
        var indices = b.Indices16(GltfBuilder.QuadIndices);
        b.Mesh("Quad", GltfBuilder.Primitive(position, normal, uv, tangent, indices));

        var mesh = BakeMesh(Path, b.ToGltf(), new MemoryFiles(), "meshes/Quad");

        Assert.SequenceEqual(new[] { 0f, 1f, 0f, -1f }, Enumerable.Range(0, 4).Select(c => F(mesh, 2, MeshVertexLayout.TangentOffset, c)));
    }

    [Case]
    public static void Interleaved_buffer_views_and_every_index_and_uv_width_are_read()
    {
        var b = new GltfBuilder();
        var position = b.InterleavedVec3AndVec2(GltfBuilder.QuadPositions, GltfBuilder.QuadUvs, out var uv);
        var wide = b.Indices32([0, 1, 2, 0, 2, 3]);
        var narrow = b.Indices8([0, 1, 2, 0, 2, 3]);
        var packedUv = b.NormalizedUvs16([0, 65535, 65535, 65535, 65535, 0, 0, 0]);
        var normal = b.Floats(GltfBuilder.QuadNormals, "VEC3");
        b.Mesh("Wide", GltfBuilder.Primitive(position, normal, uv: uv, indices: wide));
        b.Mesh("Narrow", GltfBuilder.Primitive(position, normal, uv: packedUv, indices: narrow));
        var model = b.ToGltf();

        var first = BakeMesh(Path, model, new MemoryFiles(), "meshes/Wide");
        Assert.SequenceEqual(new[] { 0, 1, 2, 0, 2, 3 }, Enumerable.Range(0, 6).Select(i => Index(first, i)));
        Assert.SequenceEqual(GltfBuilder.QuadUvs.Skip(2).Take(2), Enumerable.Range(0, 2).Select(c => F(first, 1, MeshVertexLayout.UvOffset, c)));

        var second = BakeMesh(Path, model, new MemoryFiles(), "meshes/Narrow");
        Assert.SequenceEqual(new[] { 0, 1, 2, 0, 2, 3 }, Enumerable.Range(0, 6).Select(i => Index(second, i)));
        Assert.SequenceEqual(new[] { 1f, 1f }, Enumerable.Range(0, 2).Select(c => F(second, 1, MeshVertexLayout.UvOffset, c)));
        Assert.SequenceEqual(new[] { 1f, 0f }, Enumerable.Range(0, 2).Select(c => F(second, 2, MeshVertexLayout.UvOffset, c)));
    }

    [Case]
    public static void A_mesh_with_more_than_65535_vertices_gets_32_bit_indices()
    {
        var b = new GltfBuilder();
        var positions = new float[70000 * 3];
        var normals = new float[70000 * 3];
        for (var v = 0; v < 70000; v++)
        {
            normals[(v * 3) + 2] = 1;
        }

        positions[(69999 * 3) + 0] = 5;
        var position = b.Floats(positions, "VEC3");
        var normal = b.Floats(normals, "VEC3");
        var indices = b.Indices32([0, 1, 69999]);
        b.Mesh("Big", GltfBuilder.Primitive(position, normal, indices: indices));

        var mesh = BakeMesh(Path, b.ToGltf(), new MemoryFiles(), "meshes/Big");

        Assert.Equal(true, mesh.WideIndices);
        Assert.Equal(3, mesh.IndexCount);
        Assert.Equal(70000, mesh.VertexCount);
        Assert.Equal(69999, Index(mesh, 2));
        Assert.Equal(5f, F(mesh, 69999, MeshVertexLayout.PositionOffset, 0));
    }

    [Case]
    public static void Primitives_of_one_mesh_share_buffers_and_keep_their_own_materials()
    {
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var indicesA = b.Indices16([0, 1, 2]);
        var indicesB = b.Indices16([0, 2, 3]);
        var red = b.Material("Red", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[1,0,0,1]}");
        var blue = b.Material("Blue", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0,0,1,1]}");
        b.Mesh("Two", GltfBuilder.Primitive(position, indices: indicesA, material: red), GltfBuilder.Primitive(position, indices: indicesB, material: blue));

        var mesh = BakeMesh(Path, b.ToGltf(), new MemoryFiles(), "meshes/Two");

        Assert.Equal(2, mesh.Submeshes.Count);
        Assert.SequenceEqual(new[] { 0, 3 }, mesh.Submeshes.Select(s => s.FirstIndex));
        Assert.SequenceEqual(new[] { 3, 3 }, mesh.Submeshes.Select(s => s.IndexCount));
        Assert.SequenceEqual(new[] { AssetId.FromPath(Path, "materials/Red").Value, AssetId.FromPath(Path, "materials/Blue").Value }, mesh.Submeshes.Select(s => s.Material));

        // Each primitive is flat-shaded alone (no normals given), so its three vertices are its own: six in all, the second three starting at index 3.
        Assert.Equal(6, mesh.VertexCount);
        Assert.SequenceEqual(new[] { 0, 1, 2, 3, 4, 5 }, Enumerable.Range(0, 6).Select(i => Index(mesh, i)));
    }

    [Case]
    public static void Meshes_and_materials_without_a_usable_name_are_named_by_index()
    {
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        var one = b.Material("same", "\"emissiveFactor\":[1,0,0]");
        var two = b.Material("same", "\"emissiveFactor\":[0,1,0]");
        var three = b.Material("a/b", "\"emissiveFactor\":[0,0,1]");
        b.Mesh("Quad", GltfBuilder.Primitive(position, material: one), GltfBuilder.Primitive(position, material: two), GltfBuilder.Primitive(position, material: three));
        b.Mesh("Quad", GltfBuilder.Primitive(position));

        var sources = GltfSources.Expand(Path, b.ToGltf(), new MemoryFiles());

        Assert.SequenceEqual(new[] { "materials/0", "materials/1", "materials/2" }, sources.Where(s => s.Kind == "material").Select(s => s.Fragment!));
        Assert.SequenceEqual(new[] { "meshes/0", "meshes/1" }, sources.Where(s => s.Kind == "mesh").Select(s => s.Fragment!));
    }

    [Case]
    public static void A_model_the_importer_cannot_honour_is_refused_with_a_message_that_says_why()
    {
        var b = new GltfBuilder();
        var position = b.Floats(GltfBuilder.QuadPositions, "VEC3");
        b.Mesh("Lines", GltfBuilder.Primitive(position, mode: 1));
        AssertRefused(b.ToGltf(), "mode 1", "Lines");

        var plain = GltfBuilder.Quad(out _);
        AssertRefused(plain.ToGltf("\"extensionsRequired\":[\"KHR_draco_mesh_compression\"]"), "KHR_draco_mesh_compression");
        AssertRefused(Encoding.UTF8.GetBytes("this is not json"), "JSON");
        AssertRefused(Encoding.UTF8.GetBytes("{\"asset\":{\"version\":\"1.0\"}}"), "2.0");

        var missing = new GltfBuilder();
        missing.ImageFile("nowhere.png");
        var pos = missing.Floats(GltfBuilder.QuadPositions, "VEC3");
        var tex = missing.Texture(0);
        var material = missing.Material("M", $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{tex}}}}}");
        missing.Mesh("Quad", GltfBuilder.Primitive(pos, material: material));
        AssertRefused(missing.ToGltf(), "nowhere.png");

        var second = new GltfBuilder();
        var p = second.Floats(GltfBuilder.QuadPositions, "VEC3");
        var t = second.Floats(GltfBuilder.QuadUvs, "VEC2");
        var img = second.ImageFile("photo.jpg");
        var tx = second.Texture(img);
        var mat = second.Material("M", $"\"pbrMetallicRoughness\":{{\"baseColorTexture\":{{\"index\":{tx},\"texCoord\":1}}}}");
        second.Mesh("Quad", GltfBuilder.Primitive(p, uv: t, material: mat));
        AssertRefused(second.ToGltf(), "texCoord");
    }

    private static void AssertRefused(byte[] model, params string[] mentions)
    {
        try
        {
            var files = new MemoryFiles().AddPng("models/photo.jpg", 2, 2, 1);
            var sources = GltfSources.Expand(Path, model, files);
            var request = Request(Path, model, files);
            request.Sets.Add(new AssetSetSource("all.set", Path + "\n"));
            _ = sources;
            ContentBaker.Bake(request);
        }
        catch (GltfException exception)
        {
            foreach (var word in mentions)
            {
                Assert.True(exception.Message.Contains(word), $"the message should mention '{word}': {exception.Message}");
            }

            return;
        }
        catch (BakeException exception) when (exception.InnerException is GltfException inner || exception.Message.Contains("GltfException") || exception.Diagnostics.Count > 0)
        {
            var text = exception.Message + " " + exception.InnerException?.Message;
            foreach (var word in mentions)
            {
                Assert.True(text.Contains(word), $"the message should mention '{word}': {text}");
            }

            return;
        }

        throw new CaseAssertionException("the model should have been refused");
    }
}

internal static class BakeRequestExtensions
{
    public static BakeRequest WithSets(this BakeRequest request, string name, string text)
    {
        request.Sets.Add(new AssetSetSource(name, text));
        return request;
    }
}
