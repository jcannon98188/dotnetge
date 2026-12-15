using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Platform.Desktop.Tests;

/// <summary>The desktop Storage Areas on a real temporary directory: atomic replace, failure, and the mapping of names to file names.</summary>
[TestClass]
public sealed class FileStorageTests
{
    private string _root = string.Empty;

    [TestInitialize]
    public void CreateRoot() => _root = Path.Combine(Path.GetTempPath(), "dngeg-storage-" + Guid.NewGuid().ToString("N"));

    [TestCleanup]
    public void DeleteRoot()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [TestMethod]
    public void A_written_blob_reads_back_and_the_areas_are_separate()
    {
        var storage = new FileStorage(_root);

        Assert.AreEqual(StorageStatus.Ok, storage.Write(StorageArea.UserData, "save", [1, 2, 3]));
        Assert.AreEqual(StorageStatus.Ok, storage.Write(StorageArea.Cache, "save", [9]));

        Assert.AreEqual(StorageStatus.Ok, storage.Read(StorageArea.UserData, "save", out var user));
        Assert.AreEqual(StorageStatus.Ok, storage.Read(StorageArea.Cache, "save", out var cache));
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, user);
        CollectionAssert.AreEqual(new byte[] { 9 }, cache);
    }

    [TestMethod]
    public void Reading_a_missing_blob_is_NotFound_with_no_bytes()
    {
        var storage = new FileStorage(_root);

        Assert.AreEqual(StorageStatus.NotFound, storage.Read(StorageArea.UserData, "nothing", out var data));
        Assert.AreEqual(0, data.Length);
    }

    [TestMethod]
    public void A_shorter_write_replaces_the_whole_blob_and_leaves_no_tail()
    {
        var storage = new FileStorage(_root);
        storage.Write(StorageArea.UserData, "save", new byte[100]);

        storage.Write(StorageArea.UserData, "save", [7, 7]);

        Assert.AreEqual(2, new FileInfo(storage.PathOf(StorageArea.UserData, "save")).Length);
    }

    [TestMethod]
    public void A_failed_write_reports_Failed_and_leaves_the_old_blob_whole()
    {
        var storage = new FileStorage(_root);
        storage.Write(StorageArea.UserData, "save", [1, 2, 3]);
        storage.FailNextWrite = true;

        Assert.AreEqual(StorageStatus.Failed, storage.Write(StorageArea.UserData, "save", [9, 9, 9, 9]));

        storage.Read(StorageArea.UserData, "save", out var data);
        CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, data);
        Assert.IsFalse(storage.FailNextWrite, "the failure is for one write only");
        Assert.AreEqual(StorageStatus.Ok, storage.Write(StorageArea.UserData, "save", [4]));
    }

    [TestMethod]
    public void A_write_that_cannot_replace_its_target_fails_and_leaves_no_temporary_file()
    {
        var storage = new FileStorage(_root);
        storage.Write(StorageArea.UserData, "other", [5]);
        // A directory standing where the blob would go makes the replace impossible.
        Directory.CreateDirectory(storage.PathOf(StorageArea.UserData, "save"));

        Assert.AreEqual(StorageStatus.Failed, storage.Write(StorageArea.UserData, "save", [1, 2, 3]));

        Assert.AreEqual(0, Directory.GetFileSystemEntries(storage.TemporaryDirectory(StorageArea.UserData)).Length, "the staged file was removed");
        storage.Read(StorageArea.UserData, "other", out var other);
        CollectionAssert.AreEqual(new byte[] { 5 }, other);
    }

    [TestMethod]
    public void A_write_to_an_unusable_root_fails_instead_of_throwing()
    {
        Directory.CreateDirectory(_root);
        var blocked = Path.Combine(_root, "file-not-directory");
        File.WriteAllText(blocked, "x");
        var storage = new FileStorage(blocked);

        Assert.AreEqual(StorageStatus.Failed, storage.Write(StorageArea.UserData, "save", [1]));
        Assert.AreEqual(StorageStatus.NotFound, storage.Read(StorageArea.UserData, "save", out _));
    }

    [TestMethod]
    public void A_successful_write_leaves_exactly_one_file_and_no_temporary_one()
    {
        var storage = new FileStorage(_root);

        storage.Write(StorageArea.UserData, "save", [1]);
        storage.Write(StorageArea.UserData, "save", [2]);

        Assert.AreEqual(1, Directory.GetFiles(Path.GetDirectoryName(storage.PathOf(StorageArea.UserData, "save"))!).Length);
        Assert.AreEqual(0, Directory.GetFileSystemEntries(storage.TemporaryDirectory(StorageArea.UserData)).Length);
    }

    [TestMethod]
    [DataRow("save")]
    [DataRow("Save")]
    [DataRow("a b")]
    [DataRow("slot:1")]
    [DataRow("what?*<>|\"")]
    [DataRow("café")]
    [DataRow("\U0001F600")]
    [DataRow("CON")]
    [DataRow("nul.txt")]
    [DataRow(".hidden")]
    [DataRow("trailing.")]
    [DataRow("trailing ")]
    [DataRow("100%")]
    public void Every_name_maps_to_a_file_name_every_file_system_accepts(string name)
    {
        var file = FileStorage.FileNameFor(name);

        Assert.IsTrue(file.Length > 0);
        Assert.IsTrue(file.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '_' or '-' or '.' or '+' or '%' or 'A' or 'B' or 'C' or 'D' or 'E' or 'F'), file);
        Assert.IsFalse(file.StartsWith('.'), "a stored file is never hidden: temporary files own the leading dot");
        Assert.IsFalse(file.EndsWith('.'), "Windows trims a trailing dot");
        var stem = file.Split('.')[0];
        Assert.IsFalse(new[] { "con", "prn", "aux", "nul", "com1", "lpt1" }.Contains(stem), "a Windows device name: " + file);
    }

    [TestMethod]
    public void Different_names_never_share_a_file_even_on_a_case_insensitive_file_system()
    {
        var names = new[] { "save", "Save", "SAVE", "sAve", "save.", "save%", "save+", "a b", "a%20b", "ab", "é", "%c3%a9", "%C3%A9" };

        var files = names.Select(FileStorage.FileNameFor).ToList();

        Assert.AreEqual(names.Length, new HashSet<string>(files, StringComparer.OrdinalIgnoreCase).Count, string.Join(", ", files));
    }

    [TestMethod]
    public void Plain_lowercase_names_stay_readable()
    {
        Assert.AreEqual("save-1_a", FileStorage.FileNameFor("save-1_a"));
    }
}
