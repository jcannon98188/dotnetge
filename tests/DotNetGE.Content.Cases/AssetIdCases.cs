using DotNetGE.Assets;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Content.Cases;

/// <summary>Asset Ids and typed Asset References (ADR 0017, ADR 0023).</summary>
public static class AssetIdCases
{
    private sealed class Texture;

    private sealed class Sound;

    private struct HoldsReference
    {
        public AssetRef<Texture> Albedo;
        public AssetRef<Sound> Hit;
    }

    // Compiles only if T is unmanaged, which is what a Component field must be (ADR 0002).
    private static bool RequiresUnmanaged<T>(T value)
        where T : unmanaged => value.Equals(value);

    [Case]
    public static void An_Asset_Id_is_the_64_bit_FNV_1a_hash_of_the_path_bytes()
    {
        // Published FNV-1a 64-bit test vectors, so the expected values do not come from this engine's own code.
        Assert.Equal(0xaf63dc4c8601ec8cUL, AssetId.FromPath("a").Value);
        Assert.Equal(0x85944171f73967e8UL, AssetId.FromPath("foobar").Value);
        // FNV-1a 64 of the UTF-8 bytes of "sprites/hero.png", computed outside the engine with Node.
        Assert.Equal(0x7e9bb637779db75fUL, AssetId.FromPath("sprites/hero.png").Value);
    }

    [Case]
    public static void A_path_is_normalised_to_forward_slashes_and_rooted_at_the_content_folder()
    {
        var expected = AssetId.FromPath("sprites/hero.png");

        Assert.Equal(expected, AssetId.FromPath("sprites\\hero.png"));
        Assert.Equal(expected, AssetId.FromPath("/sprites/hero.png"));
        Assert.Equal(expected, AssetId.FromPath("./sprites/hero.png"));
    }

    [Case]
    public static void Case_is_preserved_so_two_casings_are_two_Assets()
    {
        Assert.NotEqual(AssetId.FromPath("sprites/Hero.png"), AssetId.FromPath("sprites/hero.png"));
    }

    [Case]
    public static void A_fragment_names_a_Sub_asset_and_the_bare_path_names_the_default_Asset()
    {
        var file = AssetId.FromPath("models/tree.glb");
        var trunk = AssetId.FromPath("models/tree.glb", "Trunk");

        Assert.NotEqual(file, trunk);
        Assert.Equal(AssetId.FromPath("models/tree.glb#Trunk"), trunk);
        Assert.NotEqual(trunk, AssetId.FromPath("models/tree.glb", "Leaves"));
    }

    [Case]
    public static void An_Asset_Reference_carries_only_the_id_and_is_blittable()
    {
        Assert.Equal(sizeof(ulong), System.Runtime.CompilerServices.Unsafe.SizeOf<AssetRef<Texture>>());
        Assert.Equal(sizeof(ulong) * 2, System.Runtime.CompilerServices.Unsafe.SizeOf<HoldsReference>());

        var held = new HoldsReference { Albedo = new AssetRef<Texture>(AssetId.FromPath("a.png")), Hit = new AssetRef<Sound>(AssetId.FromPath("hit.wav")) };
        Assert.True(RequiresUnmanaged(held), "a Component holding Asset References must satisfy the unmanaged constraint");
        Assert.NotEqual(held.Albedo.Id, held.Hit.Id);

        var reference = new AssetRef<Texture>(AssetId.FromPath("a.png"));
        Assert.Equal(AssetId.FromPath("a.png"), reference.Id);
        Assert.False(reference.IsNull);
        Assert.True(default(AssetRef<Texture>).IsNull);
        Assert.Equal(reference, new AssetRef<Texture>(AssetId.FromPath("a.png")));
    }

    [Case]
    public static void A_path_that_is_invalid_on_a_V1_platform_is_named_with_its_reason()
    {
        Assert.NotNull(AssetPaths.Validate("sprites/he?llo.png"));
        Assert.NotNull(AssetPaths.Validate("sprites/CON.png"));
        Assert.NotNull(AssetPaths.Validate("sprites/trailing."));
        Assert.NotNull(AssetPaths.Validate("sprites/../secret.png"));
        Assert.NotNull(AssetPaths.Validate(""));
        Assert.Null(AssetPaths.Validate("sprites/hero.png"));
    }
}
