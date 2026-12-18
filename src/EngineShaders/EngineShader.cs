namespace DotNetGE.EngineShaders;

/// <summary>The shaders the engine ships (ADR 0009). The Debug UI draws through <see cref="Gui"/>.</summary>
[UnstableApi]
public enum EngineShader
{
    /// <summary>The 2D Renderer's sprite shader.</summary>
    Sprite,

    /// <summary>The 2D Renderer's lit sprite shader.</summary>
    LitSprite,

    /// <summary>The 3D Renderer's metallic-roughness shader.</summary>
    Pbr,

    /// <summary>The 3D Renderer's metallic-roughness shader for skinned and morphed meshes.</summary>
    PbrSkinned,

    /// <summary>The 3D Renderer's shadow map shader.</summary>
    Shadow,

    /// <summary>The 3D Renderer's shadow map shader for skinned and morphed meshes.</summary>
    ShadowSkinned,

    /// <summary>The GUI Renderer's shader, which also draws the Debug UI.</summary>
    Gui,

    /// <summary>The Particle Renderer's simulation kernel, a compute shader.</summary>
    ParticleKernel,

    /// <summary>The Particle Renderer's draw shader.</summary>
    ParticleDraw,

    /// <summary>The 3D Renderer's tone-mapping resolve, which draws the floating-point target its meshes were drawn into onto the presentation target.</summary>
    ToneMap,
}
