using System;
using System.IO;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Recordings.Cases;

/// <summary>
/// The Recording format (ADR 0020, ADR 0016): an append-only stream of versioned records, so a reader skips record types it does not know, reads every
/// older version and refuses a newer one.
/// </summary>
public static class FormatCases
{
    // "DNRC", the container version, then the Start record: type, version, length 8, two integers. The next record starts here.
    private const int AfterStart = 8 + 8 + 8;

    [Case]
    public static void A_record_type_the_reader_does_not_know_is_skipped()
    {
        using var capture = new Capture(spawnInStartup: true);
        var recording = capture.RunScenario();
        var bytes = recording.ToBytes();

        // A record of a type a later engine might add, in the middle of the stream and again at its end.
        byte[] unknown = [0xE7, 0x03, 0x01, 0x00, 0x03, 0x00, 0x00, 0x00, 1, 2, 3];
        var spliced = new byte[bytes.Length + 2 * unknown.Length];
        Array.Copy(bytes, 0, spliced, 0, AfterStart);
        Array.Copy(unknown, 0, spliced, AfterStart, unknown.Length);
        Array.Copy(bytes, AfterStart, spliced, AfterStart + unknown.Length, bytes.Length - AfterStart);
        Array.Copy(unknown, 0, spliced, spliced.Length - unknown.Length, unknown.Length);

        var read = Recording.FromBytes(spliced);

        Assert.Equal(2, read.SkippedRecords);
        Assert.Equal(recording.Frames.Count, read.Frames.Count);
        Assert.True(ReplayCases.Replay(read).Succeeded, "skipping the unknown records leaves a Recording that replays");
        Assert.SequenceEqual(bytes, read.ToBytes(), "what was skipped is not written back");
    }

    [Case]
    public static void A_record_of_a_newer_version_is_refused()
    {
        using var capture = new Capture(spawnInStartup: true);
        var bytes = capture.RunScenario().ToBytes();
        Assert.Equal(16, bytes[AfterStart]);
        Assert.Equal(0, bytes[AfterStart + 1]);

        // The first Frame record claims a version no engine has written yet: skipping it would change what the Game is shown, so reading must fail.
        bytes[AfterStart + 2] = 99;

        var error = Assert.Throws<InvalidDataException>(() => Recording.FromBytes(bytes));
        Assert.True(error.Message.Contains("newer engine", StringComparison.Ordinal), error.Message);
    }

    [Case]
    public static void A_future_container_version_is_refused()
    {
        using var capture = new Capture(spawnInStartup: true);
        var bytes = capture.RunScenario().ToBytes();
        bytes[4] = 2;

        Assert.Throws<InvalidDataException>(() => Recording.FromBytes(bytes));
    }

    [Case]
    public static void Bytes_that_are_not_a_Recording_or_that_end_early_are_refused()
    {
        using var capture = new Capture(spawnInStartup: true);
        var bytes = capture.RunScenario().ToBytes();

        Assert.Throws<InvalidDataException>(() => Recording.FromBytes([]));
        Assert.Throws<InvalidDataException>(() => Recording.FromBytes(new byte[64]));
        Assert.Throws<InvalidDataException>(() => Recording.FromBytes(bytes.AsSpan(0, bytes.Length - 3)));
        Assert.Throws<InvalidDataException>(() => Recording.FromBytes(bytes.AsSpan(0, 8)));
    }

    [Case]
    public static void The_Recording_bytes_are_deterministic()
    {
        using var first = new Capture(spawnInStartup: true);
        using var second = new Capture(spawnInStartup: true);

        Assert.SequenceEqual(first.RunScenario().ToBytes(), second.RunScenario().ToBytes(), "the same session records the same bytes");
    }
}
