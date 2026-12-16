using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using DotNetGE.Tools.DevLauncher;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;

namespace DotNetGE.Tests.DevLauncher;

/// <summary>The watcher says a new build has landed only once the file has stopped changing.</summary>
[TestClass]
public sealed class ModuleWatcherTests
{
    private static bool WaitForChange(ModuleWatcher watcher, TimeSpan limit)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < limit)
        {
            if (watcher.TakeChange())
            {
                return true;
            }

            Thread.Sleep(10);
        }

        return false;
    }

    [TestMethod]
    public void A_rebuilt_module_is_reported_once_after_it_settles()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(DevHostTests.MoversSource);
        using var watcher = new ModuleWatcher(sandbox.ModulePath, TimeSpan.FromMilliseconds(100));
        Assert.IsFalse(watcher.TakeChange(), "nothing has changed yet");

        sandbox.Build(DevHostTests.MoversSource);

        Assert.IsTrue(WaitForChange(watcher, TimeSpan.FromSeconds(10)), "the rebuilt file is reported");
        Assert.IsFalse(watcher.TakeChange(), "a change is reported once");
    }

    [TestMethod]
    public void A_file_that_keeps_changing_is_not_reported_until_it_is_quiet()
    {
        using var sandbox = new Sandbox();
        sandbox.Build(DevHostTests.MoversSource);
        using var watcher = new ModuleWatcher(sandbox.ModulePath, TimeSpan.FromMilliseconds(600));

        File.AppendAllText(sandbox.ModulePath, "x");
        Thread.Sleep(100);

        Assert.IsFalse(watcher.TakeChange(), "the build may still be writing");
        Assert.IsTrue(WaitForChange(watcher, TimeSpan.FromSeconds(10)), "it is reported once it has settled");
    }
}
