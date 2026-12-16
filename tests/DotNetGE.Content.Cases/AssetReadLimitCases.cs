using System;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Content.Cases;

/// <summary>
/// A loader of a long Asset that stays in its Content Pack (an Audio Stream, ADR 0025) asks for the head of the Asset only and is told where the rest lives, so the
/// Asset Service never reads it whole and the loader can read ranges of it later through the Content Area.
/// </summary>
public static class AssetReadLimitCases
{
    private sealed class HeadLoader : AssetLoader<Blob>
    {
        public override string Kind => "sound";

        public override int ReadLimit => 40;

        public AssetContentRange Range { get; private set; }

        public IContentArea? Area { get; private set; }

        public override Blob Decode(AssetDecodeContext context)
        {
            Range = context.Content;
            Area = context.ContentArea;
            return new Blob("sound", context.Data.ToArray(), context.Dependencies);
        }
    }

    [Case]
    public static void A_loader_with_a_read_limit_is_given_only_the_head_of_its_Asset_and_told_where_the_rest_lives()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var area = Harness.AreaOf(baked);
        var service = new AssetService(area);
        var loader = new HeadLoader();
        service.RegisterLoader(loader);
        service.Mount();
        var theme = Harness.Ref("audio/music/theme.wav");
        var source = Fixture.Pattern(5000, 9);

        service.Load(theme);
        Harness.Settle(service);

        Assert.True(service.TryGet(theme, out var blob), "the Asset should have loaded");
        Assert.Equal(40, blob!.Data.Length);
        Assert.True(blob.Data.AsSpan().SequenceEqual(source.AsSpan(0, 40)), "the loader was given the first bytes of the Asset");
        Assert.Equal(5000, loader.Range.Length);
        Assert.True(loader.Range.Pack.Length > 0, "the range names its pack");
        Assert.True(ReferenceEquals(area, loader.Area), "the loader is given the Content Area the service reads from");

        var assetReads = 0;
        foreach (var read in area.Reads)
        {
            if (read.Name == loader.Range.Pack && read.Offset == loader.Range.Offset)
            {
                assetReads++;
                Assert.Equal(40, read.Length);
            }
        }

        Assert.Equal(1, assetReads);

        // The rest of the Asset is where the range says: reading it through the area gives the bytes that were baked.
        var rest = area.Read(loader.Range.Pack, loader.Range.Offset + 40, loader.Range.Length - 40);
        Assert.Equal(ContentReadStatus.Complete, rest.Poll());
        Assert.True(rest.Data.AsSpan().SequenceEqual(source.AsSpan(40)), "the range reads back the rest of the Asset");
    }

    [Case]
    public static void A_loader_without_a_read_limit_still_reads_its_Asset_whole()
    {
        var baked = ContentBaker.Bake(Fixture.Request());
        var service = Harness.Mounted(baked, out var loaders);
        var theme = Harness.Ref("audio/music/theme.wav");

        service.Load(theme);
        Harness.Settle(service);

        Assert.True(service.TryGet(theme, out var blob), "the Asset should have loaded");
        Assert.Equal(5000, blob!.Data.Length);
        Assert.Equal(1, loaders.Sound.Decoded);
    }
}
