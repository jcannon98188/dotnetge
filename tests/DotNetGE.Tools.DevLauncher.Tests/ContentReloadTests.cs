using System;
using System.IO;
using System.Linq;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Graphics.Assets;
using DotNetGE.Hosting;
using DotNetGE.Systems;
using DotNetGE.Tools.DevLauncher;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.DevLauncher;

/// <summary>
/// Independent reload of Assets and Shaders in the dev launcher (ADR 0004, ADR 0017): a folder of sources is baked into a running Game's Content Area, and changing a texture or a Shader
/// source gives the Game new data behind the same <see cref="AssetRef{T}"/> without reloading the Game Module; a Shader that does not compile is reported and the previous one stays active.
/// </summary>
[TestClass]
public sealed class ContentReloadTests
{
    private const string Hero = "textures/hero.png";
    private const string Lit = "shaders/lit.wgsl";

    private static readonly TimeSpan s_settle = TimeSpan.FromMilliseconds(50);

    /// <summary>What the test's texture loader makes: the baked texture, which names its size.</summary>
    private sealed class Texture
    {
        public Texture(BakedTexture baked)
        {
            Baked = baked;
        }

        public BakedTexture Baked { get; }

        public bool Released { get; set; }
    }

    private sealed class TextureLoader : AssetLoader<Texture>
    {
        public override string Kind => "texture";

        public override Texture Decode(AssetDecodeContext context) => new(BakedTexture.Parse(context.Data.ToArray()));

        public override void Release(Texture asset) => asset.Released = true;
    }

    private sealed class Running : IDisposable
    {
        public Running(ContentFolder folder)
        {
            Content = new ContentReloader(folder.Directory, s_settle);
            Game = new Game(Array.Empty<SystemDescriptor>(), new GameOptions { ContentArea = Content.Area });
            Assets = Game.Assets!;
            Assets.RegisterLoader(new TextureLoader());
            Assets.RegisterLoader(new ShaderAssetLoader());
        }

        public ContentReloader Content { get; }

        public Game Game { get; }

        public AssetService Assets { get; }

        public void Frames(int count) => Sandbox.RunFrames(Game, count);

        public void FramesUntilSettled()
        {
            for (var i = 0; i < 200; i++)
            {
                Frames(1);
                if (!Assets.IsReloading && Assets.LoadingCount == 0)
                {
                    return;
                }
            }

            Assert.Fail("the Asset Service did not settle in 200 Frames");
        }

        public void Dispose()
        {
            Game.Dispose();
            Content.Dispose();
        }
    }

    [TestMethod]
    public void Changing_a_texture_updates_the_running_Game_and_the_reference_stays_valid()
    {
        using var folder = new ContentFolder();
        folder.Write(Hero, ContentFolder.Png(4, 200, 30, 30));
        using var run = new Running(folder);
        var hero = new AssetRef<Texture>(AssetId.FromPath(Hero));
        run.Assets.Load(hero);
        run.FramesUntilSettled();
        Assert.IsTrue(run.Assets.TryGet(hero, out var before));
        Assert.AreEqual(4, before!.Baked.Width);

        folder.Write(Hero, ContentFolder.Png(8, 30, 30, 200));
        var result = run.Content.Reload(run.Assets);
        run.FramesUntilSettled();

        Assert.IsTrue(result.Applied);
        CollectionAssert.AreEqual(new[] { AssetId.FromPath(Hero) }, result.Changed.ToArray());
        Assert.AreEqual(0, result.Problems.Count, string.Join("; ", result.Problems));
        Assert.AreEqual(AssetState.Ready, run.Assets.GetStatus(hero).State);
        Assert.IsTrue(run.Assets.TryGet(hero, out var after), "the same reference still resolves");
        Assert.AreEqual(8, after!.Baked.Width, "the Game sees the new texture");
        Assert.IsTrue(before.Released, "the old texture was released");
        Assert.IsFalse(after.Released);
        Assert.AreEqual(1, run.Assets.GetReferenceCount(hero.Id));
    }

    [TestMethod]
    public void Changing_a_Shader_source_updates_the_running_Game_and_the_reference_stays_valid()
    {
        using var folder = new ContentFolder();
        folder.Write(Lit, ContentFolder.RedShader);
        using var run = new Running(folder);
        var lit = new AssetRef<ShaderAsset>(AssetId.FromPath(Lit));
        run.Assets.Load(lit);
        run.FramesUntilSettled();
        Assert.IsTrue(run.Assets.TryGet(lit, out var before));
        var redModule = before!.Variants[0].Spirv.ToArray();

        folder.Write(Lit, ContentFolder.BlueShader);
        var result = run.Content.Reload(run.Assets);
        run.FramesUntilSettled();

        Assert.AreEqual(0, result.Problems.Count, string.Join("; ", result.Problems));
        Assert.AreEqual(AssetState.Ready, run.Assets.GetStatus(lit).State);
        Assert.IsTrue(run.Assets.TryGet(lit, out var after));
        Assert.AreNotSame(before, after);
        Assert.IsFalse(redModule.AsSpan().SequenceEqual(after!.Variants[0].Spirv), "the module the Game uses is the new one");
        Assert.AreEqual(0, run.Assets.GetReloadFailure(lit.Id).Length);
    }

    [TestMethod]
    public void A_Shader_that_does_not_compile_is_reported_and_the_previous_Shader_stays_active()
    {
        using var folder = new ContentFolder();
        folder.Write(Lit, ContentFolder.RedShader);
        folder.Write(Hero, ContentFolder.Png(4, 1, 2, 3));
        using var run = new Running(folder);
        var lit = new AssetRef<ShaderAsset>(AssetId.FromPath(Lit));
        var hero = new AssetRef<Texture>(AssetId.FromPath(Hero));
        run.Assets.Load(lit);
        run.Assets.Load(hero);
        run.FramesUntilSettled();
        Assert.IsTrue(run.Assets.TryGet(lit, out var before));
        var beforeBytes = before!.Variants[0].Spirv.ToArray();

        folder.Write(Lit, ContentFolder.BrokenShader);
        folder.Write(Hero, ContentFolder.Png(8, 1, 2, 3));
        var broken = run.Content.Reload(run.Assets);
        run.FramesUntilSettled();

        Assert.IsTrue(broken.Applied, "the rest of the content still reloads");
        Assert.IsTrue(broken.Problems.Count > 0, "the compile error is reported");
        Assert.IsTrue(broken.Problems.Any(p => p.StartsWith(Lit + "(", StringComparison.Ordinal) && p.Contains("WGSL", StringComparison.Ordinal)), string.Join("; ", broken.Problems));
        CollectionAssert.AreEqual(new[] { AssetId.FromPath(Hero) }, broken.Changed.ToArray(), "the Shader is not among what changed");
        Assert.IsTrue(run.Assets.TryGet(lit, out var during));
        Assert.AreSame(before, during, "the previous Shader is the instance behind the reference");
        Assert.IsTrue(beforeBytes.AsSpan().SequenceEqual(during!.Variants[0].Spirv));
        Assert.AreEqual(AssetState.Ready, run.Assets.GetStatus(lit).State);
        Assert.IsTrue(run.Assets.TryGet(hero, out var texture));
        Assert.AreEqual(8, texture!.Baked.Width, "the texture beside it did reload");

        // Fixing the source loads the new Shader and the report is gone.
        folder.Write(Lit, ContentFolder.BlueShader);
        var fixedUp = run.Content.Reload(run.Assets);
        run.FramesUntilSettled();

        Assert.AreEqual(0, fixedUp.Problems.Count, string.Join("; ", fixedUp.Problems));
        Assert.IsTrue(run.Assets.TryGet(lit, out var after));
        Assert.IsFalse(beforeBytes.AsSpan().SequenceEqual(after!.Variants[0].Spirv));
    }

    [TestMethod]
    public void A_texture_that_is_not_a_readable_PNG_is_reported_and_the_previous_texture_stays_active()
    {
        using var folder = new ContentFolder();
        folder.Write(Hero, ContentFolder.Png(4, 9, 9, 9));
        using var run = new Running(folder);
        var hero = new AssetRef<Texture>(AssetId.FromPath(Hero));
        run.Assets.Load(hero);
        run.FramesUntilSettled();
        Assert.IsTrue(run.Assets.TryGet(hero, out var before));

        folder.Write(Hero, "this is not a PNG");
        var result = run.Content.Reload(run.Assets);
        run.FramesUntilSettled();

        Assert.IsTrue(result.Problems.Any(p => p.StartsWith(Hero + ":", StringComparison.Ordinal)), string.Join("; ", result.Problems));
        Assert.AreEqual(0, result.Changed.Count);
        Assert.IsTrue(run.Assets.TryGet(hero, out var after));
        Assert.AreSame(before, after);
        Assert.IsFalse(before!.Released);
    }

    [TestMethod]
    public void A_Shader_that_imports_another_reloads_when_the_import_changes()
    {
        using var folder = new ContentFolder();
        folder.Write("shaders/color.wgsl", "fn color() -> vec4<f32> { return vec4<f32>(1.0, 0.0, 0.0, 1.0); }\n");
        folder.Write(Lit, "#import shaders/color.wgsl\n@vertex fn vs(@builtin(vertex_index) i: u32) -> @builtin(position) vec4<f32> { return vec4<f32>(0.0, 0.0, 0.0, 1.0); }\n"
            + "@fragment fn fs() -> @location(0) vec4<f32> { return color(); }\n");
        using var run = new Running(folder);
        var lit = new AssetRef<ShaderAsset>(AssetId.FromPath(Lit));
        run.Assets.Load(lit);
        run.FramesUntilSettled();
        Assert.IsTrue(run.Assets.TryGet(lit, out var before));

        folder.Write("shaders/color.wgsl", "fn color() -> vec4<f32> { return vec4<f32>(0.0, 1.0, 0.0, 1.0); }\n");
        var result = run.Content.Reload(run.Assets);
        run.FramesUntilSettled();

        Assert.AreEqual(0, result.Problems.Count, string.Join("; ", result.Problems));
        Assert.IsTrue(result.Changed.Contains(AssetId.FromPath(Lit)), "the importing Shader changed");
        Assert.IsTrue(run.Assets.TryGet(lit, out var after));
        Assert.AreNotSame(before, after);
    }

    [TestMethod]
    public void Content_that_cannot_be_built_the_first_time_is_refused_with_the_reason()
    {
        using var folder = new ContentFolder();
        folder.Write(Lit, ContentFolder.BrokenShader);

        var failure = Assert.ThrowsExactly<ContentBuildException>(() => new ContentReloader(folder.Directory, s_settle));

        StringAssert.Contains(failure.Message, Lit);
        Assert.ThrowsExactly<ContentBuildException>(() => new ContentReloader(Path.Combine(folder.Directory, "missing"), s_settle));
    }

    [TestMethod]
    public void Saving_a_file_in_the_folder_is_reported_once_after_it_settles()
    {
        using var folder = new ContentFolder();
        folder.Write(Hero, ContentFolder.Png(4, 1, 1, 1));
        using var content = new ContentReloader(folder.Directory, TimeSpan.FromMilliseconds(100));
        Assert.IsFalse(content.TakeChange(), "nothing has changed yet");

        folder.Write(Hero, ContentFolder.Png(8, 1, 1, 1));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var seen = false;
        while (clock.Elapsed < TimeSpan.FromSeconds(10) && !seen)
        {
            seen = content.TakeChange();
            System.Threading.Thread.Sleep(10);
        }

        Assert.IsTrue(seen, "the change is reported");
        Assert.IsFalse(content.TakeChange(), "and only once");
    }

    [TestMethod]
    public void A_read_keeps_the_bytes_of_the_bake_it_was_started_against()
    {
        var area = new ReloadableContentArea();
        area.Replace(new System.Collections.Generic.Dictionary<string, byte[]> { ["a"] = [1, 2, 3, 4] });
        var started = area.Read("a", 1, 2);
        area.Replace(new System.Collections.Generic.Dictionary<string, byte[]> { ["a"] = [9, 9, 9, 9] });

        Assert.AreEqual(ContentReadStatus.Complete, started.Poll());
        CollectionAssert.AreEqual(new byte[] { 2, 3 }, started.Data);
        Assert.AreEqual(ContentReadStatus.Failed, area.Read("missing", 0, -1).Poll());
        Assert.AreEqual(ContentReadStatus.Failed, area.Read("a", 3, 5).Poll());
        CollectionAssert.AreEqual(new byte[] { 9, 9 }, area.Read("a", 2, -1).Data);
    }
}
