using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Platform.Headless.Cases;

/// <summary>The Storage Area contract of ADRs 0016 and 0033 on the headless layer: path-free, asynchronous, a completion event per write, atomic replace.</summary>
public static class StorageCases
{
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(20);
    private static readonly byte[] Long = [1, 2, 3, 4, 5, 6, 7, 8];
    private static readonly byte[] Short = [9, 9];

    [Case]
    public static void A_write_completes_in_a_later_Frame_with_its_id_and_the_data_is_stored()
    {
        var ids = new List<int>();
        using var recorder = new Recorder((platform, frame) =>
        {
            if (frame == 0)
            {
                ids.Add(platform.WriteStorage(StorageArea.UserData, "save", Long));
            }
        });
        var layer = new HeadlessPlatformLayer();
        layer.Run(recorder.Game);

        layer.Step(Frame);
        Assert.False(recorder.Frames[0].Has(InputEventKind.StorageWriteCompleted), "never in the Frame that issued the write");
        layer.Step(Frame);
        layer.Step(Frame);

        var done = recorder.Frames[1].Of(InputEventKind.StorageWriteCompleted).ToArray();
        Assert.Equal(1, done.Length);
        Assert.Equal(ids[0], done[0].A);
        Assert.Equal((int)StorageStatus.Ok, done[0].B);
        Assert.False(recorder.Frames[2].Has(InputEventKind.StorageWriteCompleted), "reported once");
        Assert.SequenceEqual(Long, layer.ReadStored(StorageArea.UserData, "save")!);
    }

    [Case]
    public static void Write_ids_are_distinct_and_completions_arrive_in_issue_order()
    {
        var ids = new List<int>();
        using var recorder = new Recorder((platform, frame) =>
        {
            if (frame == 0)
            {
                ids.Add(platform.WriteStorage(StorageArea.UserData, "a", Short));
                ids.Add(platform.WriteStorage(StorageArea.Cache, "b", Short));
                ids.Add(platform.WriteStorage(StorageArea.UserData, "a", Long));
            }
        });
        var layer = new HeadlessPlatformLayer();
        layer.Run(recorder.Game);

        layer.Step(Frame);
        layer.Step(Frame);

        Assert.Equal(3, ids.Distinct().Count());
        Assert.SequenceEqual(ids, recorder.Frames[1].Of(InputEventKind.StorageWriteCompleted).Select(e => e.A).ToArray());
    }

    [Case]
    public static void A_write_replaces_the_whole_content_so_a_shorter_write_leaves_no_tail()
    {
        using var recorder = new Recorder((platform, frame) =>
        {
            if (frame == 0)
            {
                platform.WriteStorage(StorageArea.UserData, "save", Long);
            }
            else if (frame == 1)
            {
                platform.WriteStorage(StorageArea.UserData, "save", Short);
            }
        });
        var layer = new HeadlessPlatformLayer();
        layer.Run(recorder.Game);

        layer.Step(Frame);
        layer.Step(Frame);
        layer.Step(Frame);

        Assert.SequenceEqual(Short, layer.ReadStored(StorageArea.UserData, "save")!);
    }

    [Case]
    public static void A_failed_write_reports_failure_and_leaves_the_previous_content_whole()
    {
        var ids = new List<int>();
        using var recorder = new Recorder((platform, frame) =>
        {
            if (frame == 0)
            {
                platform.WriteStorage(StorageArea.UserData, "save", Long);
            }
            else if (frame == 1)
            {
                ids.Add(platform.WriteStorage(StorageArea.UserData, "save", Short));
            }
        });
        var layer = new HeadlessPlatformLayer();
        layer.Run(recorder.Game);

        layer.Step(Frame);
        layer.FailNextStorageWrite();
        layer.Step(Frame);
        layer.Step(Frame);

        var done = recorder.Frames[2].Of(InputEventKind.StorageWriteCompleted).Single();
        Assert.Equal(ids[0], done.A);
        Assert.Equal((int)StorageStatus.Failed, done.B);
        Assert.SequenceEqual(Long, layer.ReadStored(StorageArea.UserData, "save")!);
    }

    [Case]
    public static void The_two_Storage_Areas_are_separate_places()
    {
        using var recorder = new Recorder((platform, frame) =>
        {
            if (frame == 0)
            {
                platform.WriteStorage(StorageArea.UserData, "x", Short);
                platform.WriteStorage(StorageArea.Cache, "x", Long);
            }
        });
        var layer = new HeadlessPlatformLayer();
        layer.Run(recorder.Game);

        layer.Step(Frame);

        Assert.SequenceEqual(Short, layer.ReadStored(StorageArea.UserData, "x")!);
        Assert.SequenceEqual(Long, layer.ReadStored(StorageArea.Cache, "x")!);
    }

    [Case]
    public static void A_read_returns_the_stored_bytes_in_a_later_Frame_or_NotFound()
    {
        var ids = new List<int>();
        using var recorder = new Recorder((platform, frame) =>
        {
            if (frame == 0)
            {
                platform.WriteStorage(StorageArea.UserData, "save", Long);
            }
            else if (frame == 1)
            {
                ids.Add(platform.ReadStorage(StorageArea.UserData, "save"));
                ids.Add(platform.ReadStorage(StorageArea.UserData, "missing"));
                ids.Add(platform.ReadStorage(StorageArea.Cache, "save"));
            }
        });
        var layer = new HeadlessPlatformLayer();
        layer.Run(recorder.Game);

        layer.Step(Frame);
        layer.Step(Frame);
        Assert.False(recorder.Frames[1].Has(InputEventKind.StorageReadCompleted), "never in the Frame that issued the read");
        layer.Step(Frame);

        var frame2 = recorder.Frames[2];
        var reads = frame2.Events.Select((e, i) => (e, i)).Where(p => p.e.Kind == InputEventKind.StorageReadCompleted).ToArray();
        Assert.Equal(3, reads.Length);
        Assert.Equal(ids[0], reads[0].e.A);
        Assert.Equal((int)StorageStatus.Ok, reads[0].e.B);
        Assert.SequenceEqual(Long, frame2.Data[reads[0].i]);
        Assert.Equal((int)StorageStatus.NotFound, reads[1].e.B);
        Assert.Equal(0, frame2.Data[reads[1].i].Length);
        Assert.Equal((int)StorageStatus.NotFound, reads[2].e.B);
    }

    [Case]
    public static void Storage_names_are_path_free()
    {
        using var game = new Game([]);
        var platform = game.Services.Get<PlatformService>();

        Assert.Throws<ArgumentException>(() => platform.WriteStorage(StorageArea.UserData, "", Short));
        Assert.Throws<ArgumentException>(() => platform.WriteStorage(StorageArea.UserData, "dir/file", Short));
        Assert.Throws<ArgumentException>(() => platform.WriteStorage(StorageArea.UserData, "dir\\file", Short));
        Assert.Throws<ArgumentException>(() => platform.ReadStorage(StorageArea.Cache, ".."));
        Assert.Throws<ArgumentNullException>(() => platform.ReadStorage(StorageArea.Cache, null!));
    }

    [Case]
    public static void Writes_issued_in_the_final_Suspending_Frame_are_stored_before_the_layer_is_suspended_and_complete_after_the_resume()
    {
        var ids = new List<int>();
        using var recorder = new Recorder((platform, frame) =>
        {
            if (platform.Request.Lifecycle == LifecycleState.Suspending)
            {
                ids.Add(platform.WriteStorage(StorageArea.UserData, "autosave", Long));
            }
        });
        var layer = new HeadlessPlatformLayer();
        layer.Run(recorder.Game);
        layer.Step(Frame);

        layer.Suspend();

        Assert.True(layer.IsSuspended, "suspended");
        Assert.SequenceEqual(Long, layer.ReadStored(StorageArea.UserData, "autosave")!);
        Assert.Equal(2, recorder.Frames.Count);
        layer.Resume();
        layer.Step(Frame);
        Assert.Equal(ids[0], recorder.Frames[2].Of(InputEventKind.StorageWriteCompleted).Single().A);
    }
}
