using DotNetGE.Testing.Cases;

namespace DotNetGE.Images.Cases;

/// <summary>
/// The Renderers' scenes on the Direct3D 12 Backend (ADR 0008, ADR 0020, ADR 0033): the 2D, 3D, GUI, tilemap, Debug UI, Crate Dash and 2D stress demo pictures the Vulkan Backend made the goldens of, drawn through the Graphics
/// Service on the D3D12 Backend with the engine's own shaders lowered to DXIL, and read back. Each picture must match its golden within the <c>d3d12-</c> tolerances of <c>tolerances.json</c>; the sprite scene
/// draws a translucent image over others, so it also holds the Backend's blend state to the Vulkan result, and the scenes draw their batches with a first instance, which the DXIL lowering of
/// <c>instance_index</c> must honour. The Vulkan Cases keep the texels worked out by hand: a Backend cannot pass here by agreeing with a wrong golden, because the golden is held to those.
/// </summary>
public static class D3D12SceneCases
{
    private const string Prefix = "d3d12-";

    [Case(ImageCapabilities.D3D12)]
    public static void The_sprite_scene_with_its_translucent_image_matches_the_Vulkan_golden() => Matches(Scenes.Sprites);

    [Case(ImageCapabilities.D3D12)]
    public static void The_lit_sprite_scene_matches_the_Vulkan_golden() => Matches(Scenes.Lit);

    [Case(ImageCapabilities.D3D12)]
    public static void The_GUI_scene_matches_the_Vulkan_golden() => Matches(Scenes.Gui);

    [Case(ImageCapabilities.D3D12)]
    public static void The_Debug_UI_scene_matches_the_Vulkan_golden() => Matches(Scenes.DebugUi);

    [Case(ImageCapabilities.D3D12)]
    public static void The_PBR_scene_matches_the_Vulkan_golden() => Matches(Scenes.Pbr);

    [Case(ImageCapabilities.D3D12)]
    public static void The_PBR_scene_with_the_suns_shadow_matches_the_Vulkan_golden() => Matches(Scenes.PbrShadow);

    [Case(ImageCapabilities.D3D12)]
    public static void The_PBR_scene_with_the_cameras_exposure_raised_matches_the_Vulkan_golden() => Matches(Scenes.PbrExposed);

    [Case(ImageCapabilities.D3D12)]
    public static void The_material_scene_with_its_wrap_modes_and_occlusion_matches_the_Vulkan_golden() => Matches(Scenes.PbrMaterials);

    [Case(ImageCapabilities.D3D12)]
    public static void The_skinned_ribbons_match_the_Vulkan_golden() => Matches(Scenes.Skinned);

    [Case(ImageCapabilities.D3D12)]
    public static void The_posed_glTF_ribbons_match_the_Vulkan_golden() => Matches(Scenes.SkinnedGltf);

    [Case(ImageCapabilities.D3D12)]
    public static void The_skinned_ribbon_with_its_shadow_matches_the_Vulkan_golden() => Matches(Scenes.SkinnedShadow);

    [Case(ImageCapabilities.D3D12)]
    public static void The_wall_with_its_alpha_masked_shadow_matches_the_Vulkan_golden() => Matches(Scenes.MaskedShadow);

    [Case(ImageCapabilities.D3D12)]
    public static void The_orthogonal_tilemap_matches_the_Vulkan_golden() => Matches(TilemapScene.Orthogonal);

    [Case(ImageCapabilities.D3D12)]
    public static void The_isometric_tilemap_matches_the_Vulkan_golden() => Matches(TilemapScene.Isometric);

    [Case(ImageCapabilities.D3D12)]
    public static void The_hexagonal_tilemap_matches_the_Vulkan_golden() => Matches(TilemapScene.Hexagonal);

    [Case(ImageCapabilities.D3D12)]
    public static void Crate_Dash_matches_the_Vulkan_golden() => Matches(Scenes.CrateDash);

    [Case(ImageCapabilities.D3D12)]
    public static void The_2D_stress_demo_matches_the_Vulkan_golden() => Matches(Scenes.Stress2D);

    private static void Matches(Scene scene)
    {
        using var context = ImageContext.Open(ImageBackendKind.D3D12);
        var pixels = scene.Render(context);

        Goldens.AssertMatches(scene, pixels, context, ImageTolerances.Load(), Prefix);
    }
}
