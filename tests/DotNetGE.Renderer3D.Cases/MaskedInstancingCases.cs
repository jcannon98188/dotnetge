using System.Linq;
using System.Numerics;
using DotNetGE.Graphics;
using DotNetGE.Graphics.Cases;
using DotNetGE.Rhi;
using DotNetGE.Rhi.CommandStream;
using DotNetGE.Rhi.Null;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Renderer3D.Cases;

/// <summary>
/// Alpha-masked shadows (ADR 0038) together with instancing (ADR 0037) on the null Backend: the masked shadow shader reads its object by the instance index in both entry points, so a run of identical masked
/// casters has to be one draw that binds the Material once, and a run has to share its override Material because a masked caster samples it. That the batched shadow is the unbatched one is the image Cases' business.
/// </summary>
public static class MaskedInstancingCases
{
    private static readonly MeshLight[] s_sun = [Fixtures.Sun(new Vector3(-1, -1, -1))];

    private static MeshCandidate At(BakedModels models, string mesh, ulong entity, float z, MaterialAsset? material = null) =>
        Fixtures.Candidate(models, mesh, entity, -0.5f, -0.5f, z, material: material);

    /// <summary>The commands of the shadow pass, the first render pass of a frame.</summary>
    private static DecodedCommand[] ShadowPass(RecordedFrame frame) =>
        Stage.Encoded(frame).Skip(1).TakeWhile(c => c.Opcode != Opcode.EndRenderPass).ToArray();

    private static (uint InstanceCount, uint FirstInstance)[] ShadowDraws(RecordedFrame frame) =>
        ShadowPass(frame).Where(c => c.Opcode == Opcode.DrawIndexed).Select(d => (d.U32("instanceCount"), d.U32("firstInstance"))).ToArray();

    private static bool HasFragmentStage(Stage stage, DecodedCommand setPipeline) => stage.PipelineCreated(setPipeline.U64("pipeline")).U64("fragmentModule") != 0UL;

    [Case]
    public static void Masked_casters_of_one_mesh_are_one_instanced_shadow_draw_that_binds_the_material_once()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var meshes = Enumerable.Range(0, 4).Select(i => At(stage.Models, "Leaf", (ulong)(i + 1), -5 - i)).ToArray();

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes, s_sun);

        Assert.Equal(new MeshRenderStats(Passes: 2, Draws: 1, ShadowDraws: 1, Instances: 4, ShadowInstances: 4), stats);
        Assert.SequenceEqual(new[] { (4u, 0u) }, ShadowDraws(frame), "the four leaves are one draw over their four objects");
        var pass = ShadowPass(frame);
        Assert.True(HasFragmentStage(stage, pass.Single(c => c.Opcode == Opcode.SetPipeline)), "drawn by the masked pipeline, which samples the Material, in one run");
        Assert.Equal(1, pass.Count(c => c.Opcode == Opcode.SetBindGroup && c.U32("index") == 1), "the Material is bound once for the run");
    }

    [Case]
    public static void Masked_casters_of_one_mesh_are_a_draw_each_when_instancing_is_off()
    {
        var stage = Stage.Create(Fixtures.Scene());
        stage.Renderer.InstancingEnabled = false;
        var meshes = Enumerable.Range(0, 4).Select(i => At(stage.Models, "Leaf", (ulong)(i + 1), -5 - i)).ToArray();

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes, s_sun);

        Assert.Equal(new MeshRenderStats(Passes: 2, Draws: 4, ShadowDraws: 4, Instances: 4, ShadowInstances: 4), stats);
        Assert.SequenceEqual(new[] { (1u, 0u), (1u, 1u), (1u, 2u), (1u, 3u) }, ShadowDraws(frame), "each leaf by its index in the list");
    }

    /// <summary>
    /// Copper (opaque) and steel (opaque) drawn with the leaf's masked Material, and leaf drawn with the copper Material: the Material a caster is drawn with decides its pipeline, so a run is the casters that share
    /// the mesh <i>and</i> the override, and a copper mesh with a masked override does not share a draw with one that has none.
    /// </summary>
    [Case]
    public static void Casters_of_one_mesh_with_different_override_materials_are_separate_shadow_draws_each_with_its_own_pipeline()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var leaf = stage.Models.GetMaterial("Leaf");
        var meshes = new[]
        {
            At(stage.Models, "Copper", 1, -5, leaf),
            At(stage.Models, "Copper", 2, -6),
            At(stage.Models, "Copper", 3, -7, leaf),
            At(stage.Models, "Copper", 4, -8),
        };

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes, s_sun);

        Assert.Equal(new MeshRenderStats(Passes: 2, Draws: 2, ShadowDraws: 2, Instances: 4, ShadowInstances: 4), stats);
        Assert.SequenceEqual(new[] { (2u, 0u), (2u, 2u) }, ShadowDraws(frame), "the two plain coppers (no override sorts first), then the two coppers drawn as leaf");
        var pipelines = ShadowPass(frame).Where(c => c.Opcode == Opcode.SetPipeline).ToArray();
        Assert.Equal(2, pipelines.Length);
        Assert.True(!HasFragmentStage(stage, pipelines[0]), "the plain coppers keep the depth-only pipeline");
        Assert.True(HasFragmentStage(stage, pipelines[1]), "the coppers with the leaf's Material cast a masked shadow");
    }

    [Case]
    public static void A_masked_run_and_an_opaque_run_in_one_frame_are_each_one_draw_and_the_light_group_is_bound_after_each_pipeline()
    {
        var stage = Stage.Create(Fixtures.Scene());
        var meshes = new[]
        {
            At(stage.Models, "Copper", 1, -5),
            At(stage.Models, "Leaf", 2, -6),
            At(stage.Models, "Copper", 3, -7),
            At(stage.Models, "Leaf", 4, -8),
        };

        var (frame, stats) = stage.Draw([Fixtures.Input(Fixtures.Looking())], meshes, s_sun);

        Assert.Equal(2, stats.ShadowDraws);
        Assert.Equal(4, stats.ShadowInstances);
        Assert.SequenceEqual(new[] { (2u, 0u), (2u, 2u) }, ShadowDraws(frame), "two coppers, then two leaves (the order the objects were grouped in)");
        var pass = ShadowPass(frame);
        var pipelines = pass.Where(c => c.Opcode == Opcode.SetPipeline).ToArray();
        Assert.Equal(2, pipelines.Length);
        Assert.True(!HasFragmentStage(stage, pipelines[0]) && HasFragmentStage(stage, pipelines[1]), "the opaque run first, then the masked one");
        Assert.Equal(2, pass.Count(c => c.Opcode == Opcode.SetBindGroup && c.U32("index") == 0), "the light's group is bound after each pipeline");
    }
}
