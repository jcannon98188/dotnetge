using System;
using System.Collections.Generic;
using System.Numerics;

namespace Stress3D.Presentation;

/// <summary>
/// The demo's art, made by code so the sample carries no content folder (ADR 0044): four 64 by 64 textures (ground, crate, stone and an alpha-masked leaf), the glTF model that holds the world's meshes
/// and the skinned figure with its walk, and the 3 by 5 pixel glyphs of the counter's font. Everything is a pure function of its inputs, so the bake is the same bytes on every run.
/// </summary>
public static class StressArt
{
    /// <summary>The side of every texture, in texels: a multiple of four, so it compresses to BC7 blocks whole.</summary>
    public const int TextureSize = 64;

    /// <summary>The path of the model in the Content Pack.</summary>
    public const string ModelPath = "models/world.gltf";

    /// <summary>The names of the meshes of the props, indexed by <see cref="Prop.Kind"/>: a crate, a stone pillar, a pyramid and a tuft of foliage.</summary>
    public static readonly string[] PropMeshes = ["Box", "Pillar", "Pyramid", "Foliage"];

    /// <summary>The ground, a square 140 metres across.</summary>
    public const string GroundMesh = "Ground";

    /// <summary>The skinned figure the crowd is made of.</summary>
    public const string WalkerMesh = "Walker";

    /// <summary>The name of the figure's skeleton.</summary>
    public const string SkeletonName = "Figure";

    /// <summary>The name of the walk clip, one second long and looping.</summary>
    public const string ClipName = "Walk";

    /// <summary>How long the walk clip is, in seconds.</summary>
    public const double ClipSeconds = 1.0;

    /// <summary>How many joints the figure has.</summary>
    public const int JointCount = 7;

    /// <summary>The text of the pixel atlas the counter's glyphs are packed into.</summary>
    public const string AtlasText = "{ \"preset\": \"pixel\", \"images\": [\"sprites/\"] }";

    /// <summary>The path of the pixel atlas.</summary>
    public const string AtlasPath = "sprites/hud.atlas";

    /// <summary>The name of the glyph sprite for a character in the atlas.</summary>
    public static string GlyphSprite(char c) => "sprites/g" + ((int)c).ToString("x2", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The name of the white square sprite in the atlas, which the counter's panel and bar are made from.</summary>
    public const string SolidSprite = "sprites/solid";

    // The 3 by 5 font: five rows of three columns, # for a lit pixel. Upper case, digits and a few marks; a space is a gap and has no glyph.
    private static readonly Dictionary<char, string> s_font = new()
    {
        ['0'] = "### #.# #.# #.# ###", ['1'] = ".#. ##. .#. .#. ###", ['2'] = "### ..# ### #.. ###", ['3'] = "### ..# ### ..# ###",
        ['4'] = "#.# #.# ### ..# ..#", ['5'] = "### #.. ### ..# ###", ['6'] = "### #.. ### #.# ###", ['7'] = "### ..# ..# ..# ..#",
        ['8'] = "### #.# ### #.# ###", ['9'] = "### #.# ### ..# ###",
        ['A'] = ".#. #.# ### #.# #.#", ['B'] = "##. #.# ##. #.# ##.", ['C'] = ".## #.. #.. #.. .##", ['D'] = "##. #.# #.# #.# ##.",
        ['E'] = "### #.. ##. #.. ###", ['F'] = "### #.. ##. #.. #..", ['G'] = ".## #.. #.# #.# .##", ['H'] = "#.# #.# ### #.# #.#",
        ['I'] = "### .#. .#. .#. ###", ['J'] = "..# ..# ..# #.# .#.", ['K'] = "#.# #.# ##. #.# #.#", ['L'] = "#.. #.. #.. #.. ###",
        ['M'] = "#.# ### ### #.# #.#", ['N'] = "##. #.# #.# #.# #.#", ['O'] = ".#. #.# #.# #.# .#.", ['P'] = "##. #.# ##. #.. #..",
        ['Q'] = ".#. #.# #.# ### .##", ['R'] = "##. #.# ##. #.# #.#", ['S'] = ".## #.. .#. ..# ##.", ['T'] = "### .#. .#. .#. .#.",
        ['U'] = "#.# #.# #.# #.# ###", ['V'] = "#.# #.# #.# #.# .#.", ['W'] = "#.# #.# ### ### #.#", ['X'] = "#.# #.# .#. #.# #.#",
        ['Y'] = "#.# #.# .#. .#. .#.", ['Z'] = "### ..# .#. #.. ###",
        ['.'] = "... ... ... ... .#.", [':'] = "... .#. ... .#. ...", ['/'] = "..# ..# .#. #.. #..", ['-'] = "... ... ### ... ...",
        ['+'] = "... .#. ### .#. ...", ['%'] = "#.# ..# .#. #.. #.#",
    };

    /// <summary>The characters that have a glyph.</summary>
    public static IEnumerable<char> GlyphCharacters => s_font.Keys;

    /// <summary>The 3 by 5 RGBA image of a glyph: white where lit, transparent elsewhere.</summary>
    public static byte[] Glyph(char c)
    {
        var rows = s_font[c].Split(' ');
        var rgba = new byte[3 * 5 * 4];
        for (var y = 0; y < 5; y++)
        {
            for (var x = 0; x < 3; x++)
            {
                var at = ((y * 3) + x) * 4;
                rgba[at] = rgba[at + 1] = rgba[at + 2] = 255;
                rgba[at + 3] = rows[y][x] == '#' ? (byte)255 : (byte)0;
            }
        }

        return rgba;
    }

    /// <summary>A 2 by 2 opaque white image.</summary>
    public static byte[] Solid()
    {
        var rgba = new byte[2 * 2 * 4];
        Array.Fill(rgba, (byte)255);
        return rgba;
    }

    // Textures ------------------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>The ground: mown grass in two greens with a thin darker seam at the edge of the tile, so the repeats show.</summary>
    public static byte[] GroundTexture() => Paint((x, y) =>
    {
        var n = Hash(x, y, 1) % 40;
        var seam = x == 0 || y == 0;
        var r = (byte)(seam ? 40 : 66 + (n / 3));
        var g = (byte)(seam ? 70 : 118 + n);
        var b = (byte)(seam ? 38 : 58 + (n / 4));
        return (r, g, b, 255);
    });

    /// <summary>The crate: planks of warm wood with dark joints and a grain.</summary>
    public static byte[] CrateTexture() => Paint((x, y) =>
    {
        var joint = x % 16 == 0 || y == 0 || y == TextureSize - 1;
        var grain = (Hash(x / 2, y, 2) % 24) + ((y % 8) * 3);
        var r = (byte)(joint ? 70 : 168 + (grain / 2));
        var g = (byte)(joint ? 42 : 110 + (grain / 2));
        var b = (byte)(joint ? 20 : 58 + (grain / 3));
        return (r, g, b, 255);
    });

    /// <summary>The stone: grey courses of bricks with a darker mortar.</summary>
    public static byte[] StoneTexture() => Paint((x, y) =>
    {
        var row = y / 16;
        var mortar = y % 16 == 0 || (x + (row % 2 * 16)) % 32 == 0;
        var n = Hash(x, y, 3) % 28;
        var v = (byte)(mortar ? 70 : 128 + n);
        return (v, v, (byte)(v + 6), 255);
    });

    /// <summary>The leaf: three green blades that taper to a point, opaque inside and fully transparent outside, which the material cuts out (alpha mask, cutoff 0.5).</summary>
    public static byte[] LeafTexture() => Paint((x, y) =>
    {
        // y 0 is the top of the image. Blade centres and half-widths at the base, in texels; each blade narrows linearly to nothing at its tip.
        (int Centre, int Base, int Height)[] blades = [(14, 9, 60), (32, 11, 63), (50, 9, 56)];
        foreach (var (centre, baseWidth, height) in blades)
        {
            var up = TextureSize - 1 - y;
            if (up <= height)
            {
                var halfWidth = baseWidth * (height - up) / (float)height;
                if (Math.Abs(x - centre) <= halfWidth)
                {
                    var shade = (byte)(Hash(x, y, 4) % 30);
                    return ((byte)(30 + shade), (byte)(120 + (up * 90 / height) + (shade / 2)), (byte)(34 + shade), 255);
                }
            }
        }

        return (60, 140, 60, 0);
    });

    private static byte[] Paint(Func<int, int, (byte R, byte G, byte B, byte A)> pixel)
    {
        var rgba = new byte[TextureSize * TextureSize * 4];
        for (var y = 0; y < TextureSize; y++)
        {
            for (var x = 0; x < TextureSize; x++)
            {
                var (r, g, b, a) = pixel(x, y);
                var at = ((y * TextureSize) + x) * 4;
                rgba[at] = r;
                rgba[at + 1] = g;
                rgba[at + 2] = b;
                rgba[at + 3] = a;
            }
        }

        return rgba;
    }

    private static int Hash(int x, int y, int salt)
    {
        unchecked
        {
            var h = (uint)((x * 374761393) + (y * 668265263) + (salt * 2147483647));
            h = (h ^ (h >> 13)) * 1274126177u;
            return (int)((h ^ (h >> 16)) & 0x7FFFFFFF);
        }
    }

    // The model -----------------------------------------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The model, as <c>.gltf</c>: the ground, the four props and the walker. The walker is seven rigid parts (pelvis, two legs, torso, head and two arms), each on its own joint of a seven-joint skeleton,
    /// 2.45 metres tall, facing +Z; the clip swings the legs and arms in opposition, twists the torso and bobs the pelvis, once a second, ending where it begins.
    /// </summary>
    public static byte[] World()
    {
        var w = new GltfWriter();
        foreach (var texture in new[] { "ground", "crate", "stone", "leaf" })
        {
            w.Texture(w.ImageFile(texture + ".png"));
        }

        var ground = w.Material("Ground", Pbr("ground", [1f, 1f, 1f], 1f));
        var crate = w.Material("Crate", Pbr("crate", [1f, 1f, 1f], 0.8f));
        var stone = w.Material("Stone", Pbr("stone", [1f, 1f, 1f], 0.9f));
        var sand = w.Material("Sand", Pbr("stone", [1f, 0.82f, 0.5f], 0.9f));
        var leaf = w.Material("Leaf", Pbr("leaf", [1f, 1f, 1f], 1f) + ",\"alphaMode\":\"MASK\",\"alphaCutoff\":0.5,\"doubleSided\":true");
        var body = w.Material("Body", "\"pbrMetallicRoughness\":{\"baseColorFactor\":[0.85,0.32,0.22,1],\"metallicFactor\":0,\"roughnessFactor\":0.6}");

        Add(w, GroundMesh, ground, Ground());
        Add(w, "Box", crate, Box());
        Add(w, "Pillar", stone, Pillar());
        Add(w, "Pyramid", sand, Pyramid());
        Add(w, "Foliage", leaf, Foliage());

        // The walker: node 0 is the skinned mesh, nodes 1 to 7 the joints (pelvis, left leg, right leg, torso, head, left arm, right arm). Joint index is node index minus one.
        var parts = new MeshParts();
        parts.Box(new Vector3(0, 1.0f, 0), new Vector3(0.30f, 0.10f, 0.18f), 0);
        parts.Box(new Vector3(-0.2f, 0.5f, 0), new Vector3(0.14f, 0.5f, 0.14f), 1);
        parts.Box(new Vector3(0.2f, 0.5f, 0), new Vector3(0.14f, 0.5f, 0.14f), 2);
        parts.Box(new Vector3(0, 1.45f, 0), new Vector3(0.32f, 0.45f, 0.20f), 3);
        parts.Box(new Vector3(0, 2.2f, 0), new Vector3(0.20f, 0.25f, 0.20f), 4);
        parts.Box(new Vector3(-0.5f, 1.45f, 0), new Vector3(0.10f, 0.40f, 0.10f), 5);
        parts.Box(new Vector3(0.5f, 1.45f, 0), new Vector3(0.10f, 0.40f, 0.10f), 6);
        var position = w.Floats(parts.Positions(), "VEC3");
        var normal = w.Floats(parts.Normals(), "VEC3");
        var uv = w.Floats(parts.Uvs(), "VEC2");
        var indices = w.Indices16(parts.Indices());
        var joints = w.Joints16(parts.Joints());
        var weights = w.Floats(parts.Weights(), "VEC4");
        var walker = w.Mesh(WalkerMesh, GltfWriter.Primitive(position, normal, uv, indices, body, joints, weights));

        var rest = new[] { new Vector3(0, 1, 0), new Vector3(-0.2f, 1, 0), new Vector3(0.2f, 1, 0), new Vector3(0, 1, 0), new Vector3(0, 1.95f, 0), new Vector3(-0.5f, 1.85f, 0), new Vector3(0.5f, 1.85f, 0) };
        var inverseBind = new float[JointCount * 16];
        for (var j = 0; j < JointCount; j++)
        {
            float[] translation = [1f, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, -rest[j].X, -rest[j].Y, -rest[j].Z, 1];
            Array.Copy(translation, 0, inverseBind, j * 16, 16);
        }

        var inverseBindAccessor = w.Matrices(inverseBind);
        w.Node($"\"name\":\"{WalkerMesh}\",\"mesh\":{walker},\"skin\":0");
        w.Node("\"name\":\"Pelvis\",\"translation\":[0,1,0],\"children\":[2,3,4]");
        w.Node("\"name\":\"LegL\",\"translation\":[-0.2,0,0]");
        w.Node("\"name\":\"LegR\",\"translation\":[0.2,0,0]");
        w.Node("\"name\":\"Torso\",\"children\":[5,6,7]");
        w.Node("\"name\":\"Head\",\"translation\":[0,0.95,0]");
        w.Node("\"name\":\"ArmL\",\"translation\":[-0.5,0.85,0]");
        w.Node("\"name\":\"ArmR\",\"translation\":[0.5,0.85,0]");
        w.Skin(SkeletonName, [1, 2, 3, 4, 5, 6, 7], inverseBindAccessor);
        w.Scene(0, 1);

        float[] keys = [0f, 0.25f, 0.5f, 0.75f, 1f];
        float[] Swing(float amplitude) => Rotations(keys, [0, amplitude, 0, -amplitude, 0], Vector3.UnitX);
        w.Animation(
            ClipName,
            new GltfChannel(2, "rotation", keys, Swing(0.6f)),
            new GltfChannel(3, "rotation", keys, Swing(-0.6f)),
            new GltfChannel(6, "rotation", keys, Swing(-0.5f)),
            new GltfChannel(7, "rotation", keys, Swing(0.5f)),
            new GltfChannel(4, "rotation", keys, Rotations(keys, [0, 0.15f, 0, -0.15f, 0], Vector3.UnitY)),
            new GltfChannel(1, "translation", keys, [0, 1.05f, 0, 0, 1.0f, 0, 0, 1.05f, 0, 0, 1.0f, 0, 0, 1.05f, 0]));
        return w.ToGltf();
    }

    private static string Pbr(string texture, float[] tint, float roughness) =>
        $"\"pbrMetallicRoughness\":{{\"baseColorFactor\":[{F(tint[0])},{F(tint[1])},{F(tint[2])},1],\"baseColorTexture\":{{\"index\":{TextureIndex(texture)}}},\"metallicFactor\":0,\"roughnessFactor\":{F(roughness)}}}";

    // The glTF's textures are added in this order the first time a material names one; the writer is told them here so the indices are known where the material is written.
    private static int TextureIndex(string name) => name switch { "ground" => 0, "crate" => 1, "stone" => 2, "leaf" => 3, _ => throw new ArgumentException(name) };

    private static string F(float value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    private static float[] Rotations(float[] keys, float[] angles, Vector3 axis)
    {
        var values = new float[keys.Length * 4];
        for (var i = 0; i < keys.Length; i++)
        {
            var q = Quaternion.CreateFromAxisAngle(axis, angles[i]);
            values[(i * 4) + 0] = q.X;
            values[(i * 4) + 1] = q.Y;
            values[(i * 4) + 2] = q.Z;
            values[(i * 4) + 3] = q.W;
        }

        return values;
    }

    private static void Add(GltfWriter w, string name, int material, MeshParts parts)
    {
        var position = w.Floats(parts.Positions(), "VEC3");
        var normal = w.Floats(parts.Normals(), "VEC3");
        var uv = w.Floats(parts.Uvs(), "VEC2");
        var indices = w.Indices16(parts.Indices());
        w.Mesh(name, GltfWriter.Primitive(position, normal, uv, indices, material));
    }

    private static MeshParts Ground()
    {
        var parts = new MeshParts();
        parts.Face(Vector3.Zero, Vector3.UnitX * 70f, -Vector3.UnitZ * 70f, 12f, 12f, 0);
        return parts;
    }

    /// <summary>A crate 1.2 metres on a side, standing on the ground.</summary>
    private static MeshParts Box()
    {
        var parts = new MeshParts();
        parts.Box(new Vector3(0, 0.6f, 0), new Vector3(0.6f, 0.6f, 0.6f), 0);
        return parts;
    }

    /// <summary>A pillar 0.5 metres square and 3 high.</summary>
    private static MeshParts Pillar()
    {
        var parts = new MeshParts();
        parts.Box(new Vector3(0, 1.5f, 0), new Vector3(0.25f, 1.5f, 0.25f), 0, 1f, 3f);
        return parts;
    }

    /// <summary>A four-sided pyramid 1.6 metres across and 1.6 high, with no base.</summary>
    private static MeshParts Pyramid()
    {
        var parts = new MeshParts();
        var apex = new Vector3(0, 1.6f, 0);
        Vector3[] corners = [new(-0.8f, 0, -0.8f), new(0.8f, 0, -0.8f), new(0.8f, 0, 0.8f), new(-0.8f, 0, 0.8f)];
        for (var i = 0; i < 4; i++)
        {
            parts.Triangle(corners[i], corners[(i + 1) % 4], apex, new Vector3(0, 0.5f, 0));
        }

        return parts;
    }

    /// <summary>A tuft of foliage: four upright quads 1.6 metres wide and 1.8 high crossed at 45 degrees, for a material that is double sided and cut out by its alpha.</summary>
    private static MeshParts Foliage()
    {
        var parts = new MeshParts();
        for (var i = 0; i < 4; i++)
        {
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, i * MathF.PI / 4);
            parts.Face(new Vector3(0, 0.9f, 0), Vector3.Transform(Vector3.UnitX * 0.8f, turn), Vector3.UnitY * 0.9f, 1f, 1f, 0);
        }

        return parts;
    }

    /// <summary>Vertices, normals, texture coordinates, indices and the joint a vertex is bound to, collected a face at a time.</summary>
    private sealed class MeshParts
    {
        private readonly List<float> _positions = [];
        private readonly List<float> _normals = [];
        private readonly List<float> _uvs = [];
        private readonly List<ushort> _indices = [];
        private readonly List<ushort> _joints = [];

        public float[] Positions() => [.. _positions];

        public float[] Normals() => [.. _normals];

        public float[] Uvs() => [.. _uvs];

        public ushort[] Indices() => [.. _indices];

        /// <summary>Four joint ids a vertex, the first the one the vertex is bound to.</summary>
        public ushort[] Joints() => [.. _joints];

        /// <summary>One weight of 1 on the first joint.</summary>
        public float[] Weights()
        {
            var weights = new float[_joints.Count];
            for (var i = 0; i < weights.Length; i += 4)
            {
                weights[i] = 1f;
            }

            return weights;
        }

        /// <summary>A quad of centre <paramref name="centre"/> spanning <paramref name="u"/> and <paramref name="v"/> each way, counter-clockwise seen from where u cross v points.</summary>
        public void Face(Vector3 centre, Vector3 u, Vector3 v, float uTile, float vTile, int joint)
        {
            var normal = Vector3.Normalize(Vector3.Cross(u, v));
            var first = (ushort)(_positions.Count / 3);
            Vector3[] corners = [centre - u - v, centre + u - v, centre + u + v, centre - u + v];
            float[] us = [0, uTile, uTile, 0];
            float[] vs = [vTile, vTile, 0, 0];
            for (var i = 0; i < 4; i++)
            {
                Vertex(corners[i], normal, us[i], vs[i], joint);
            }

            _indices.AddRange([first, (ushort)(first + 1), (ushort)(first + 2), first, (ushort)(first + 2), (ushort)(first + 3)]);
        }

        /// <summary>The six faces of a box.</summary>
        public void Box(Vector3 centre, Vector3 half, int joint, float uTile = 1f, float vTile = 1f)
        {
            Face(centre + (Vector3.UnitZ * half.Z), Vector3.UnitX * half.X, Vector3.UnitY * half.Y, uTile, vTile, joint);
            Face(centre - (Vector3.UnitZ * half.Z), -Vector3.UnitX * half.X, Vector3.UnitY * half.Y, uTile, vTile, joint);
            Face(centre + (Vector3.UnitX * half.X), -Vector3.UnitZ * half.Z, Vector3.UnitY * half.Y, uTile, vTile, joint);
            Face(centre - (Vector3.UnitX * half.X), Vector3.UnitZ * half.Z, Vector3.UnitY * half.Y, uTile, vTile, joint);
            Face(centre + (Vector3.UnitY * half.Y), Vector3.UnitX * half.X, -Vector3.UnitZ * half.Z, uTile, vTile, joint);
            Face(centre - (Vector3.UnitY * half.Y), Vector3.UnitX * half.X, Vector3.UnitZ * half.Z, uTile, vTile, joint);
        }

        /// <summary>A triangle whose normal points away from <paramref name="inside"/>: the winding is flipped when the corners go the wrong way round.</summary>
        public void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 inside)
        {
            var normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            if (Vector3.Dot(normal, ((a + b + c) / 3) - inside) < 0)
            {
                (b, c) = (c, b);
                normal = -normal;
            }

            var first = (ushort)(_positions.Count / 3);
            Vertex(a, normal, 0, 1, 0);
            Vertex(b, normal, 1, 1, 0);
            Vertex(c, normal, 0.5f, 0, 0);
            _indices.AddRange([first, (ushort)(first + 1), (ushort)(first + 2)]);
        }

        private void Vertex(Vector3 position, Vector3 normal, float u, float v, int joint)
        {
            _positions.AddRange([position.X, position.Y, position.Z]);
            _normals.AddRange([normal.X, normal.Y, normal.Z]);
            _uvs.AddRange([u, v]);
            _joints.AddRange([(ushort)joint, 0, 0, 0]);
        }
    }
}
