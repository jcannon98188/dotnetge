using System.Collections.Generic;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Conformance.Platform;

/// <summary>The Storage Area contract of ADRs 0016 and 0033: path-free, asynchronous, a completion event for every write, atomic replace, saves in the final Frame survive suspension.</summary>
public static class StorageCases
{
    private static readonly byte[] Long = [1, 2, 3, 4, 5, 6, 7, 8];
    private static readonly byte[] Short = [9, 9];

    private static bool WriteCompleted(FrameRecord frame, int id) =>
        frame.Of(InputEventKind.StorageWriteCompleted).Any(e => e.A == id);

    private static bool ReadCompleted(FrameRecord frame, int id) =>
        frame.Of(InputEventKind.StorageReadCompleted).Any(e => e.A == id);

    [Case(PlatformCapabilities.Storage)]
    public static void A_write_completes_in_a_later_Frame_with_its_id_and_the_bytes_are_stored()
    {
        var ids = new List<int>();
        using var session = new Session((platform, frame) =>
        {
            if (frame == 0)
            {
                ids.Add(platform.WriteStorage(StorageArea.UserData, "save", Long));
            }
        });

        session.Pump(1);
        var done = session.PumpUntil(f => WriteCompleted(f, ids[0]), after: 0);

        Assert.NotNull(done);
        Assert.False(WriteCompleted(session.Frames[0], ids[0]), "never in the Frame that issued the write");
        var completion = done!.Of(InputEventKind.StorageWriteCompleted).Single(e => e.A == ids[0]);
        Assert.Equal((int)StorageStatus.Ok, completion.B);
        Assert.SequenceEqual(Long, session.Harness.ReadStored(StorageArea.UserData, "save")!);
    }

    [Case(PlatformCapabilities.Storage)]
    public static void Write_ids_are_distinct_and_every_write_is_reported_once()
    {
        var ids = new List<int>();
        using var session = new Session((platform, frame) =>
        {
            if (frame == 0)
            {
                ids.Add(platform.WriteStorage(StorageArea.UserData, "a", Short));
                ids.Add(platform.WriteStorage(StorageArea.Cache, "b", Short));
                ids.Add(platform.WriteStorage(StorageArea.UserData, "a", Long));
            }
        });

        session.Pump(1);
        session.PumpUntil(f => ids.All(id => session.Frames.Any(g => WriteCompleted(g, id))), after: 0);
        session.Pump(3);

        Assert.Equal(3, ids.Distinct().Count());
        var reported = session.Frames.SelectMany(f => f.Of(InputEventKind.StorageWriteCompleted)).Select(e => e.A).ToArray();
        Assert.SequenceEqual(ids.OrderBy(i => i), reported.OrderBy(i => i));
    }

    [Case(PlatformCapabilities.Storage)]
    public static void A_write_replaces_the_whole_blob_so_a_shorter_write_leaves_no_tail()
    {
        var ids = new List<int>();
        using var session = new Session((platform, frame) =>
        {
            if (frame == 0)
            {
                ids.Add(platform.WriteStorage(StorageArea.UserData, "save", Long));
            }
            else if (frame == 1)
            {
                ids.Add(platform.WriteStorage(StorageArea.UserData, "save", Short));
            }
        });

        session.Pump(2);
        session.PumpUntil(f => ids.Count == 2 && WriteCompleted(f, ids[1]), after: 1);

        Assert.SequenceEqual(Short, session.Harness.ReadStored(StorageArea.UserData, "save")!);
    }

    [Case(PlatformCapabilities.Storage)]
    public static void The_two_Storage_Areas_are_separate_namespaces()
    {
        var ids = new List<int>();
        using var session = new Session((platform, frame) =>
        {
            if (frame == 0)
            {
                ids.Add(platform.WriteStorage(StorageArea.UserData, "same", Long));
                ids.Add(platform.WriteStorage(StorageArea.Cache, "same", Short));
            }
        });

        session.Pump(1);
        session.PumpUntil(f => ids.All(id => session.Frames.Any(g => WriteCompleted(g, id))), after: 0);

        Assert.SequenceEqual(Long, session.Harness.ReadStored(StorageArea.UserData, "same")!);
        Assert.SequenceEqual(Short, session.Harness.ReadStored(StorageArea.Cache, "same")!);
    }

    [Case(PlatformCapabilities.Storage)]
    public static void A_read_returns_the_stored_bytes_or_NotFound()
    {
        var ids = new List<int>();
        var reads = new List<int>();
        using var session = new Session((platform, frame) =>
        {
            if (frame == 0)
            {
                ids.Add(platform.WriteStorage(StorageArea.UserData, "save", Long));
            }
            else if (reads.Count == 0 && platform.Input.Events.ToArray().Any(e => e.Kind == InputEventKind.StorageWriteCompleted && e.A == ids[0]))
            {
                reads.Add(platform.ReadStorage(StorageArea.UserData, "save"));
                reads.Add(platform.ReadStorage(StorageArea.UserData, "missing"));
            }
        });

        session.Pump(1);
        session.PumpUntil(f => reads.Count == 2 && ReadCompleted(f, reads[1]) && session.Frames.Any(g => ReadCompleted(g, reads[0])), after: 0);

        var found = session.Frames.Single(f => ReadCompleted(f, reads[0]));
        var foundAt = found.Events.ToList().FindIndex(e => e.Kind == InputEventKind.StorageReadCompleted && e.A == reads[0]);
        Assert.Equal((int)StorageStatus.Ok, found.Events[foundAt].B);
        Assert.SequenceEqual(Long, found.Data[foundAt]);
        var missing = session.Frames.SelectMany(f => f.Of(InputEventKind.StorageReadCompleted)).Single(e => e.A == reads[1]);
        Assert.Equal((int)StorageStatus.NotFound, missing.B);
    }

    [Case(PlatformCapabilities.Storage)]
    public static void Writes_from_the_final_Suspending_Frame_are_stored_before_the_suspension_is_acknowledged()
    {
        var ids = new List<int>();
        using var session = new Session((platform, _) =>
        {
            if (platform.Request.Lifecycle == LifecycleState.Suspending)
            {
                ids.Add(platform.WriteStorage(StorageArea.UserData, "final", Long));
            }
        });
        session.Pump(2);

        session.Harness.Suspend();

        Assert.Equal(1, ids.Count);
        var stored = session.Harness.ReadStored(StorageArea.UserData, "final");
        Assert.NotNull(stored);
        Assert.SequenceEqual(Long, stored!);
        Assert.Equal(0, session.Pump(3));

        session.Harness.Resume();
        var done = session.PumpUntil(f => WriteCompleted(f, ids[0]), after: session.Frames.Count - 1);
        Assert.NotNull(done);
        Assert.Equal((int)StorageStatus.Ok, done!.Of(InputEventKind.StorageWriteCompleted).Single(e => e.A == ids[0]).B);
    }

    [Case(PlatformCapabilities.Storage, PlatformCapabilities.StorageFaults)]
    public static void A_failed_write_reports_Failed_and_leaves_the_previous_blob_whole()
    {
        var ids = new List<int>();
        var stage = 0;
        using var session = new Session((platform, frame) =>
        {
            if (frame == 0)
            {
                ids.Add(platform.WriteStorage(StorageArea.UserData, "save", Long));
            }
            else if (stage == 1)
            {
                ids.Add(platform.WriteStorage(StorageArea.UserData, "save", Short));
                stage = 2;
            }
        });
        session.Pump(1);
        session.PumpUntil(f => WriteCompleted(f, ids[0]), after: 0);

        session.Harness.FailNextStorageWrite();
        stage = 1;
        var done = session.PumpUntil(f => ids.Count == 2 && WriteCompleted(f, ids[1]), after: session.Frames.Count - 1);

        Assert.NotNull(done);
        Assert.Equal((int)StorageStatus.Failed, done!.Of(InputEventKind.StorageWriteCompleted).Single(e => e.A == ids[1]).B);
        Assert.SequenceEqual(Long, session.Harness.ReadStored(StorageArea.UserData, "save")!);
    }
}
