using System;
using System.Collections.Generic;
using System.Linq;
using DotNetGE.Rhi.CommandStream;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.Rhi;

[TestClass]
public sealed class CommandStreamTests
{
    private static CommandStreamWriter MixedStream()
    {
        var w = new CommandStreamWriter();
        w.Begin(Opcode.CreateBuffer).U64(0x0000_0001_0000_0002UL).U64(1024).U32(0x48).Utf8("héllo").End();
        w.Begin(Opcode.WriteBuffer).U64(0x0000_0001_0000_0002UL).U64(16).Bytes(new byte[] { 1, 2, 3, 4, 5 }).End();
        w.Begin(Opcode.SetBindGroup).U32(2).U64(77).U32Array(new uint[] { 256, 512 }).End();
        w.Begin(Opcode.BeginRenderPass).Utf8("main").U64Array(new ulong[] { 9 }).U32Array(new uint[] { 1, 0 })
            .F32Array(new[] { 0.25f, 0.5f, 0.75f, 1f }).U64(0).U32(0).U32(0).F32(1f).End();
        w.Begin(Opcode.Draw).U32(3).U32(1).U32(0).U32(0).End();
        return w;
    }

    [TestMethod]
    public void Every_field_kind_round_trips_through_the_decoder()
    {
        var commands = CommandStreamReader.Decode(MixedStream().Written);

        CollectionAssert.AreEqual(
            new[] { "CreateBuffer", "WriteBuffer", "SetBindGroup", "BeginRenderPass", "Draw" },
            commands.Select(c => c.Name).ToArray());
        Assert.AreEqual(0x0000_0001_0000_0002UL, commands[0].U64("buffer"));
        Assert.AreEqual(1024UL, commands[0].U64("size"));
        Assert.AreEqual(0x48u, commands[0].U32("usage"));
        Assert.AreEqual("héllo", commands[0].Utf8("label"));
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4, 5 }, commands[1].Bytes("data").ToArray());
        Assert.AreEqual(2u, commands[2].U32("index"));
        CollectionAssert.AreEqual(new uint[] { 256, 512 }, commands[2].U32Array("dynamicOffsets").ToArray());
        CollectionAssert.AreEqual(new[] { 0.25f, 0.5f, 0.75f, 1f }, commands[3].F32Array("clearColors").ToArray());
        Assert.AreEqual(3u, commands[4].U32("vertexCount"));
    }

    [TestMethod]
    public void A_record_is_a_little_endian_header_of_opcode_then_length_in_words_followed_by_the_payload()
    {
        var w = new CommandStreamWriter();
        w.Begin(Opcode.Draw).U32(3).U32(1).U32(0).U32(0).End();

        var bytes = w.Written.ToArray();

        // Header word, then four payload words: five words, 20 bytes.
        Assert.AreEqual(20, bytes.Length);
        Assert.AreEqual((ushort)Opcode.Draw, BitConverter.ToUInt16(bytes, 0));
        Assert.AreEqual((ushort)5, BitConverter.ToUInt16(bytes, 2));
        Assert.AreEqual(3u, BitConverter.ToUInt32(bytes, 4));
        Assert.AreEqual(1u, BitConverter.ToUInt32(bytes, 8));
    }

    [TestMethod]
    public void Strings_and_blobs_are_padded_to_four_bytes_and_a_u64_is_low_word_first()
    {
        var w = new CommandStreamWriter();
        w.Begin(Opcode.DestroyBuffer).U64(0x1122_3344_5566_7788UL).End();
        w.Begin(Opcode.CreateBuffer).U64(1).U64(2).U32(3).Utf8("abc").End();

        var bytes = w.Written.ToArray();

        Assert.AreEqual(0x5566_7788u, BitConverter.ToUInt32(bytes, 4));
        Assert.AreEqual(0x1122_3344u, BitConverter.ToUInt32(bytes, 8));
        Assert.AreEqual(0, bytes.Length % 4);
        // header + 3 words of u64/u64/u32 payload (5) + length word + one padded word of text
        var second = bytes.AsSpan(12);
        Assert.AreEqual((ushort)(1 + 2 + 2 + 1 + 1 + 1), BitConverter.ToUInt16(second.ToArray(), 2));
    }

    [TestMethod]
    public void The_writer_refuses_a_field_that_the_schema_does_not_expect_there()
    {
        var w = new CommandStreamWriter();
        w.Begin(Opcode.Draw);

        Assert.ThrowsExactly<InvalidOperationException>(() => w.U64(1));
    }

    [TestMethod]
    public void The_writer_refuses_to_end_an_incomplete_record_or_begin_inside_one()
    {
        var w = new CommandStreamWriter();
        w.Begin(Opcode.Draw).U32(1);

        Assert.ThrowsExactly<InvalidOperationException>(() => w.End());
        Assert.ThrowsExactly<InvalidOperationException>(() => w.Begin(Opcode.Draw));
    }

    [TestMethod]
    public void Concatenated_segments_decode_as_the_concatenation_of_their_commands()
    {
        var queue = new CommandStreamWriter();
        queue.Begin(Opcode.DestroyBuffer).U64(5).End();
        var encoder = new CommandStreamWriter();
        encoder.Begin(Opcode.Draw).U32(6).U32(1).U32(0).U32(0).End();
        var frame = new CommandStreamWriter();
        frame.Append(queue.Written);
        frame.Append(encoder.Written);

        var commands = CommandStreamReader.Decode(frame.Written);

        CollectionAssert.AreEqual(new[] { "DestroyBuffer", "Draw" }, commands.Select(c => c.Name).ToArray());
    }

    [TestMethod]
    public void An_unknown_opcode_is_an_error_not_a_skip()
    {
        byte[] bytes = [0xFF, 0x7F, 1, 0];

        var e = Assert.ThrowsExactly<CommandStreamException>(() => CommandStreamReader.Decode(bytes));

        StringAssert.Contains(e.Message, "opcode");
    }

    [TestMethod]
    public void A_record_whose_length_disagrees_with_its_schema_is_an_error()
    {
        // A Draw record claiming only two words: the payload is cut short.
        byte[] bytes = [(byte)Opcode.Draw, 0, 2, 0, 3, 0, 0, 0];

        Assert.ThrowsExactly<CommandStreamException>(() => CommandStreamReader.Decode(bytes));
    }

    [TestMethod]
    public void Every_proper_prefix_of_a_valid_stream_is_either_whole_records_or_an_error()
    {
        var bytes = MixedStream().Written.ToArray();
        var whole = CommandStreamReader.Decode(bytes).Count;
        var boundaries = 0;

        for (var length = 0; length < bytes.Length; length++)
        {
            try
            {
                var count = CommandStreamReader.Decode(bytes.AsSpan(0, length)).Count;
                Assert.IsTrue(count < whole);
                boundaries++;
            }
            catch (CommandStreamException)
            {
            }
        }

        // The prefixes that decode are exactly the ones that end on a record boundary (including the empty prefix).
        Assert.AreEqual(whole, boundaries);
    }

    [TestMethod]
    public void Random_bytes_never_escape_as_anything_but_a_command_stream_error()
    {
        var random = new Random(0x15);
        var buffer = new byte[256];
        for (var round = 0; round < 2000; round++)
        {
            random.NextBytes(buffer);
            var length = random.Next(buffer.Length + 1) & ~3;
            // Make the first header plausible so the decoder gets past opcode lookup now and then.
            if (length >= 4 && round % 2 == 0)
            {
                buffer[0] = (byte)Opcode.Draw;
                buffer[1] = 0;
            }

            try
            {
                CommandStreamReader.Decode(buffer.AsSpan(0, length));
            }
            catch (CommandStreamException)
            {
            }
        }
    }

    [TestMethod]
    public void Every_opcode_has_a_distinct_schema_entry()
    {
        var opcodes = Enum.GetValues<Opcode>();
        var specs = CommandSchema.All;

        CollectionAssert.AreEquivalent(opcodes, specs.Select(s => s.Opcode).ToArray());
        Assert.AreEqual(specs.Count, specs.Select(s => s.Name).Distinct().Count());
        Assert.IsTrue(specs.All(s => s.Fields.Select(f => f.Name).Distinct().Count() == s.Fields.Count));
    }
}
