using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Rhi.D3D12.Tests;

/// <summary>The DXIL module blob the Backend consumes: a pack of signed containers, one per entry point.</summary>
[TestClass]
public sealed class DxilModuleTests
{
    [TestMethod]
    public void A_packed_module_unpacks_to_the_same_entries()
    {
        var entries = new List<(string, byte[])> { ("vs", [1, 2, 3]), ("fs", [4, 5]), ("main", []) };

        var blob = DxilModule.Pack(entries);

        Assert.IsTrue(DxilModule.TryUnpack(blob, out var unpacked, out _));
        Assert.AreEqual(3, unpacked.Count);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, unpacked["vs"]);
        CollectionAssert.AreEqual(new byte[] { 4, 5 }, unpacked["fs"]);
        Assert.AreEqual(0, unpacked["main"].Length);
    }

    [TestMethod]
    public void The_blob_starts_with_the_magic_and_the_entry_count()
    {
        var blob = DxilModule.Pack([("a", [9])]);

        CollectionAssert.AreEqual(new byte[] { (byte)'D', (byte)'N', (byte)'G', (byte)'X', 1, 0, 0, 0 }, blob[..8]);
    }

    [TestMethod]
    public void Something_that_is_not_a_pack_is_refused_with_a_reason()
    {
        Assert.IsFalse(DxilModule.TryUnpack([1, 2, 3, 4, 5, 6, 7, 8, 9], out var entries, out var error));
        Assert.AreEqual(0, entries.Count);
        StringAssert.Contains(error, "DNGX");
    }

    [TestMethod]
    public void A_truncated_pack_is_refused_at_every_cut()
    {
        var blob = DxilModule.Pack([("vs", [1, 2, 3, 4]), ("fs", [5, 6, 7, 8])]);

        for (var length = 8; length < blob.Length; length++)
        {
            Assert.IsFalse(DxilModule.TryUnpack(blob.AsSpan(0, length), out var entries, out var error), $"a cut at {length} bytes should be refused");
            Assert.AreEqual(0, entries.Count);
            StringAssert.Contains(error, "truncated");
        }
    }
}
