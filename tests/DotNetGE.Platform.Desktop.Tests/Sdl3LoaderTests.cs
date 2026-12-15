using System;
using System.IO;
using System.Linq;
using DotNetGE.Hosting;
using DotNetGE.Platform.Desktop;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Platform.Desktop.Tests;

/// <summary>Where the layer looks for the SDL3 library, and what it reports when it is not there. None of it needs the library.</summary>
[TestClass]
public sealed class Sdl3LoaderTests
{
    [TestMethod]
    public void An_explicit_path_is_the_only_place_looked_in()
    {
        var candidates = Sdl3Loader.Candidates("C:/elsewhere/SDL3.dll");

        CollectionAssert.AreEqual(new[] { "C:/elsewhere/SDL3.dll" }, candidates.ToArray());
    }

    [TestMethod]
    public void Without_a_path_the_application_directory_comes_before_the_system_search()
    {
        var candidates = Sdl3Loader.Candidates(null).ToArray();

        Assert.IsTrue(candidates.Length >= 2);
        Assert.AreEqual(Path.Combine(AppContext.BaseDirectory, Sdl3Loader.LibraryFileName), candidates[0]);
        Assert.AreEqual(Sdl3Loader.LibraryFileName, candidates[^1], "the bare name is the system's own search, tried last");
    }

    [TestMethod]
    public void The_runtimes_native_folder_of_a_published_app_is_searched_too()
    {
        var candidates = Sdl3Loader.Candidates(null).ToArray();

        Assert.IsTrue(candidates.Any(c => c.Replace('\\', '/').Contains("/runtimes/", StringComparison.Ordinal) && c.Replace('\\', '/').Contains("/native/", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void A_missing_library_is_reported_with_every_place_that_was_tried()
    {
        var missing = Path.Combine(Path.GetTempPath(), "dngeg-no-such-" + Guid.NewGuid().ToString("N"), Sdl3Loader.LibraryFileName);

        var loaded = Sdl3Loader.TryLoadFrom(missing, out var error);

        Assert.IsFalse(loaded);
        StringAssert.Contains(error, missing);
    }

    [TestMethod]
    public void A_missing_library_becomes_a_boot_failed_Start_up_Failure_that_names_SDL3_and_what_was_tried()
    {
        var failure = DesktopPlatformLayer.LibraryFailure("tried C:/x/SDL3.dll.");

        Assert.AreEqual(ReasonCode.BootFailed, failure.Code);
        StringAssert.Contains(failure.Detail, "SDL3");
        StringAssert.Contains(failure.Detail, "C:/x/SDL3.dll");
    }
}
