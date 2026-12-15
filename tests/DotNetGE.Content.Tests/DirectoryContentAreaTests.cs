using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Platform.Headless;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.Content;

/// <summary>The Content Area over a real directory: the one thing the Content Cases, which run in the browser too, cannot reach (ADR 0017, ADR 0020).</summary>
[TestClass]
public sealed class DirectoryContentAreaTests
{
    private string _directory = string.Empty;

    [TestInitialize]
    public void CreateDirectory()
    {
        _directory = Path.Combine(Path.GetTempPath(), "dotnetge-content-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    [TestCleanup]
    public void DeleteDirectory()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static void Finish(IContentRead read)
    {
        var clock = Stopwatch.StartNew();
        while (read.Poll() == ContentReadStatus.Pending)
        {
            Assert.IsTrue(clock.Elapsed < TimeSpan.FromSeconds(10), "the read never finished");
            Thread.Sleep(1);
        }
    }

    private static byte[] Pattern(int length) => Enumerable.Range(0, length).Select(i => (byte)(i * 7)).ToArray();

    [TestMethod]
    public void A_read_returns_the_whole_file_or_a_range_of_it()
    {
        var bytes = Pattern(5000);
        File.WriteAllBytes(Path.Combine(_directory, "a.pack"), bytes);
        var area = new DirectoryContentArea(_directory);

        var whole = area.Read("a.pack", 0, -1);
        var middle = area.Read("a.pack", 1000, 200);
        var tail = area.Read("a.pack", 4900, -1);
        Finish(whole);
        Finish(middle);
        Finish(tail);

        Assert.AreEqual(ContentReadStatus.Complete, whole.Poll());
        CollectionAssert.AreEqual(bytes, whole.Data);
        CollectionAssert.AreEqual(bytes.Skip(1000).Take(200).ToArray(), middle.Data);
        CollectionAssert.AreEqual(bytes.Skip(4900).ToArray(), tail.Data);
    }

    [TestMethod]
    public void A_finished_read_keeps_reporting_the_same_answer()
    {
        File.WriteAllBytes(Path.Combine(_directory, "a.pack"), Pattern(10));
        var read = new DirectoryContentArea(_directory).Read("a.pack", 0, -1);
        Finish(read);

        Assert.AreEqual(ContentReadStatus.Complete, read.Poll());
        Assert.AreEqual(ContentReadStatus.Complete, read.Poll());
    }

    [TestMethod]
    public void A_missing_file_is_a_failed_read_that_says_which_file()
    {
        var read = new DirectoryContentArea(_directory).Read("nothing.pack", 0, -1);
        Finish(read);

        Assert.AreEqual(ContentReadStatus.Failed, read.Poll());
        StringAssert.Contains(read.Error, "nothing.pack");
    }

    [TestMethod]
    [DataRow(0, 11)]
    [DataRow(5, 6)]
    [DataRow(11, -1)]
    [DataRow(-1, 4)]
    [DataRow(0, -2)]
    public void A_range_outside_the_file_is_a_failed_read(long offset, int length)
    {
        File.WriteAllBytes(Path.Combine(_directory, "a.pack"), Pattern(10));
        var read = new DirectoryContentArea(_directory).Read("a.pack", offset, length);
        Finish(read);

        Assert.AreEqual(ContentReadStatus.Failed, read.Poll());
    }

    [TestMethod]
    public void A_range_that_ends_exactly_at_the_end_of_the_file_is_fine()
    {
        File.WriteAllBytes(Path.Combine(_directory, "a.pack"), Pattern(10));
        var read = new DirectoryContentArea(_directory).Read("a.pack", 10, -1);
        Finish(read);

        Assert.AreEqual(ContentReadStatus.Complete, read.Poll());
        Assert.AreEqual(0, read.Data.Length);
    }

    [TestMethod]
    [DataRow("../secret.txt")]
    [DataRow("..\\secret.txt")]
    [DataRow("sub/secret.txt")]
    [DataRow("sub\\secret.txt")]
    [DataRow("/secret.txt")]
    [DataRow("C:secret.txt")]
    [DataRow("..")]
    [DataRow(".")]
    [DataRow("")]
    public void A_name_is_a_file_name_and_never_a_path_so_nothing_outside_the_directory_can_be_read(string name)
    {
        var parent = Path.GetDirectoryName(_directory)!;
        var secret = Path.Combine(parent, "secret.txt");
        Directory.CreateDirectory(Path.Combine(_directory, "sub"));
        File.WriteAllText(Path.Combine(_directory, "sub", "secret.txt"), "inside");
        File.WriteAllText(secret, "outside");
        try
        {
            var read = new DirectoryContentArea(Path.Combine(_directory)).Read(name, 0, -1);
            Finish(read);

            Assert.AreEqual(ContentReadStatus.Failed, read.Poll());
            Assert.AreEqual(0, read.Data.Length);
        }
        finally
        {
            File.Delete(secret);
        }
    }

    [TestMethod]
    public void A_read_starts_without_waiting_for_the_disk()
    {
        File.WriteAllBytes(Path.Combine(_directory, "big.pack"), Pattern(8 * 1024 * 1024));
        var area = new DirectoryContentArea(_directory);

        var reads = Enumerable.Range(0, 8).Select(_ => area.Read("big.pack", 0, -1)).ToList();
        foreach (var read in reads)
        {
            Finish(read);
            Assert.AreEqual(8 * 1024 * 1024, read.Data.Length);
        }
    }

    [TestMethod]
    public void A_directory_that_does_not_exist_is_refused_when_the_area_is_made()
    {
        Assert.ThrowsExactly<DirectoryNotFoundException>(() => new DirectoryContentArea(Path.Combine(_directory, "missing")));
    }

    [TestMethod]
    public void Baked_content_written_to_a_directory_loads_back_unchanged()
    {
        var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0", BootSet = "boot.set" };
        var hero = Pattern(3000);
        var sound = Pattern(70000);
        request.Sources.Add(new ContentSource("textures/hero.png", hero, "blob"));
        request.Sources.Add(new ContentSource("audio/jump.ogg", sound, "blob", dataDependencies: ["textures/hero.png"]));
        request.Sets.Add(new AssetSetSource("boot.set", "audio/jump.ogg\n"));
        request.Importers.Add(new CopyImporter());
        var baked = ContentBaker.Bake(request);
        baked.WriteTo(_directory);

        var service = new AssetService(new DirectoryContentArea(_directory), expectedBuildId: baked.BuildId);
        service.RegisterLoader(new BytesLoader());
        service.Mount();
        var heroRef = new AssetRef<Bytes>(AssetId.FromPath("textures/hero.png"));
        var soundRef = new AssetRef<Bytes>(AssetId.FromPath("audio/jump.ogg"));
        service.Load(new AssetSetRef(AssetId.FromPath("boot.set")));

        var clock = Stopwatch.StartNew();
        while (service.GetStatus(soundRef).State != AssetState.Ready)
        {
            Assert.AreNotEqual(AssetState.Failed, service.GetStatus(soundRef).State, service.GetStatus(soundRef).Message);
            Assert.IsTrue(clock.Elapsed < TimeSpan.FromSeconds(20), "loading never finished");
            service.Pump();
            Thread.Sleep(1);
        }

        Assert.IsTrue(service.TryGet(heroRef, out var loadedHero));
        Assert.IsTrue(service.TryGet(soundRef, out var loadedSound));
        CollectionAssert.AreEqual(hero, loadedHero!.Data);
        CollectionAssert.AreEqual(sound, loadedSound!.Data);
    }

    private sealed class Bytes
    {
        public Bytes(byte[] data)
        {
            Data = data;
        }

        public byte[] Data { get; }
    }

    private sealed class BytesLoader : AssetLoader<Bytes>
    {
        public override string Kind => "blob";

        public override Bytes Decode(AssetDecodeContext context) => new(context.Data.ToArray());
    }

    private sealed class CopyImporter : IAssetImporter
    {
        public string Kind => "blob";

        public int Version => 1;

        public byte[] Import(ImportContext context) => context.Source;
    }
}
