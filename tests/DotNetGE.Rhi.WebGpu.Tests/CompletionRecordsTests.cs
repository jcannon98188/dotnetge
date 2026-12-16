using System;
using DotNetGE.Rhi.WebGpu;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.WebGpu.Tests;

/// <summary>
/// The Completion Record wire format (ADR 0021). The golden bytes below are asserted identically by the JS executor's tests
/// (<c>tests/DotNetGE.Rhi.WebGpu.Host.Wasm/executor-cases.mjs</c>), which is what keeps the two writers and this reader agreeing.
/// </summary>
[TestClass]
public sealed class CompletionRecordsTests
{
    public static readonly (string Name, byte[] Bytes)[] Golden =
    [
        ("pipeline-ready", [0x01, 0x03, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x07, 0x00, 0x00, 0x00]),
        ("frame-done", [0x04, 0x03, 0x00, 0x00, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]),
        ("error", [0x05, 0x03, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00, 0x62, 0x6F, 0x6F, 0x6D]),
        ("readback", [0x03, 0x04, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, 0x02, 0x03, 0x00]),
    ];

    [TestMethod]
    public void The_golden_bytes_decode_to_the_records_they_stand_for()
    {
        var all = new System.Collections.Generic.List<byte>();
        foreach (var (_, bytes) in Golden)
        {
            all.AddRange(bytes);
        }

        var records = CompletionRecords.Decode(all.ToArray());

        Assert.AreEqual(4, records.Count);
        Assert.AreEqual((CompletionKind.PipelineReady, PipelineKind.Render, 7U), (records[0].Kind, records[0].Pipeline, records[0].Slot));
        Assert.AreEqual((CompletionKind.FrameDone, 5UL), (records[1].Kind, records[1].Frame));
        Assert.AreEqual("boom", records[2].Message);
        Assert.AreEqual(2U, records[3].Ticket);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, records[3].Data);
    }

    [TestMethod]
    public void The_test_helper_writes_the_golden_bytes()
    {
        CollectionAssert.AreEqual(Golden[0].Bytes, Records.PipelineReady(PipelineKind.Render, 7));
        CollectionAssert.AreEqual(Golden[1].Bytes, Records.FrameDone(5));
        CollectionAssert.AreEqual(Golden[2].Bytes, Records.Error("boom"));
        CollectionAssert.AreEqual(Golden[3].Bytes, Records.Readback(2, [1, 2, 3]));
    }

    [TestMethod]
    public void A_record_of_two_megabytes_keeps_its_length()
    {
        var data = new byte[2_097_120];
        data[^1] = 7;

        var record = CompletionRecords.Decode(Records.Readback(9, data))[0];

        Assert.AreEqual(2_097_120, record.Data!.Length);
        Assert.AreEqual((byte)7, record.Data[^1]);
    }

    [TestMethod]
    public void A_frame_index_above_32_bits_round_trips()
    {
        var record = CompletionRecords.Decode(Records.FrameDone(0x1_0000_0002))[0];
        Assert.AreEqual(0x1_0000_0002UL, record.Frame);
    }

    [TestMethod]
    public void Utf8_messages_round_trip_with_padding()
    {
        var record = CompletionRecords.Decode(Records.PipelineFailed(PipelineKind.Compute, 3, "naïve é"))[0];
        Assert.AreEqual("naïve é", record.Message);
        Assert.AreEqual(PipelineKind.Compute, record.Pipeline);
    }

    [TestMethod]
    public void Malformed_input_is_rejected()
    {
        Assert.ThrowsExactly<FormatException>(() => CompletionRecords.Decode(new byte[] { 1, 0, 3 }), "truncated header");
        Assert.ThrowsExactly<FormatException>(() => CompletionRecords.Decode(new byte[] { 0x01, 0x00, 0x09, 0x00, 0, 0, 0, 0 }), "claims more words than remain");
        Assert.ThrowsExactly<FormatException>(() => CompletionRecords.Decode(new byte[] { 0x63, 0x00, 0x01, 0x00 }), "unknown kind");
        Assert.ThrowsExactly<FormatException>(() => CompletionRecords.Decode(new byte[] { 0x04, 0x00, 0x04, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }), "bytes beyond the layout");
    }

    [TestMethod]
    public void No_bytes_decode_to_no_records()
    {
        Assert.AreEqual(0, CompletionRecords.Decode(ReadOnlySpan<byte>.Empty).Count);
    }
}
