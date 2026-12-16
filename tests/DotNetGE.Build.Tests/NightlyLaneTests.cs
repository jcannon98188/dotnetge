using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DotNetGE.Build.Tests;

/// <summary>
/// The nightly lane (ADRs 0020 and 0027): every random Case runs on fresh seeds, and the Oracle drift check runs after it. The salt is what makes
/// the seeds fresh, so what is worth pinning is that it changes every run and that nothing can force the seeds back to fixed ones.
/// </summary>
[TestClass]
public sealed class NightlyLaneTests
{
    private static Func<string, string?> Env(params (string Name, string Value)[] values)
    {
        var map = values.ToDictionary(v => v.Name, v => v.Value);
        return name => map.GetValueOrDefault(name);
    }

    [TestMethod]
    public void The_salt_is_the_run_id_and_attempt_in_GitHub_Actions_so_every_run_gets_fresh_seeds()
    {
        var first = NightlyLane.Salt(Env(("GITHUB_RUN_ID", "100"), ("GITHUB_RUN_ATTEMPT", "1")), DateTimeOffset.UnixEpoch);
        var rerun = NightlyLane.Salt(Env(("GITHUB_RUN_ID", "100"), ("GITHUB_RUN_ATTEMPT", "2")), DateTimeOffset.UnixEpoch);
        var next = NightlyLane.Salt(Env(("GITHUB_RUN_ID", "101"), ("GITHUB_RUN_ATTEMPT", "1")), DateTimeOffset.UnixEpoch);

        Assert.AreEqual("nightly-100-1", first);
        Assert.AreNotEqual(first, rerun);
        Assert.AreNotEqual(first, next);
    }

    [TestMethod]
    public void Locally_the_salt_is_the_time_so_two_runs_a_second_apart_differ()
    {
        var one = NightlyLane.Salt(Env(), new DateTimeOffset(2026, 12, 16, 3, 17, 0, TimeSpan.Zero));
        var two = NightlyLane.Salt(Env(), new DateTimeOffset(2026, 12, 16, 3, 17, 1, TimeSpan.Zero));

        Assert.AreEqual("nightly-20261216031700", one);
        Assert.AreNotEqual(one, two);
    }

    [TestMethod]
    public void An_explicit_salt_wins_so_a_failure_can_be_rerun_with_the_same_seeds()
    {
        var salt = NightlyLane.Salt(Env(("DOTNETGE_SEED_SALT", "nightly-100-1"), ("GITHUB_RUN_ID", "999")), DateTimeOffset.UnixEpoch);

        Assert.AreEqual("nightly-100-1", salt);
    }

    [TestMethod]
    public void A_forced_seed_in_the_environment_fails_the_nightly_run_because_it_would_make_the_seeds_fixed_again()
    {
        Assert.IsNull(NightlyLane.CheckEnvironment(Env()));

        var failure = NightlyLane.CheckEnvironment(Env(("DOTNETGE_SEED", "7")));

        Assert.IsNotNull(failure);
        Assert.AreEqual("DNGE0421", failure.Id);
        StringAssert.Contains(failure.Message, "DOTNETGE_SEED");
    }
}
