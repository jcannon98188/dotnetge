using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Assert = Microsoft.VisualStudio.TestTools.UnitTesting.Assert;
using CaseAssert = DotNetGE.Testing.Cases.Assert;
using CaseAssertionException = DotNetGE.Testing.Cases.CaseAssertionException;

namespace DotNetGE.Tests.TestingCases;

[TestClass]
public sealed class AssertTests
{
    private static string Failure(Action check) => Assert.ThrowsExactly<CaseAssertionException>(check).Message;

    [TestMethod]
    public void True_and_False_pass_and_fail_naming_the_expression()
    {
        CaseAssert.True(1 + 1 == 2);
        CaseAssert.False(1 + 1 == 3);

        var two = 2;
        Assert.AreEqual("Expected two == 3 to be true.", Failure(() => CaseAssert.True(two == 3)));
        Assert.AreEqual("Expected two == 2 to be false.", Failure(() => CaseAssert.False(two == 2)));
        Assert.AreEqual("custom", Failure(() => CaseAssert.True(false, "custom")));
    }

    [TestMethod]
    public void Equal_and_NotEqual_report_both_values()
    {
        CaseAssert.Equal("a", "a");
        CaseAssert.NotEqual("a", "b");

        Assert.AreEqual("Expected <1> but was <2>.", Failure(() => CaseAssert.Equal(1, 2)));
        Assert.AreEqual("ctx Expected <1> but was <2>.", Failure(() => CaseAssert.Equal(1, 2, "ctx")));
        Assert.AreEqual("Expected a value other than <3>.", Failure(() => CaseAssert.NotEqual(3, 3)));
    }

    [TestMethod]
    public void Null_and_NotNull()
    {
        CaseAssert.Null(null);
        CaseAssert.NotNull("x");

        Assert.AreEqual("Expected null but was <x>.", Failure(() => CaseAssert.Null("x")));
        Assert.AreEqual("Expected a non-null value.", Failure(() => CaseAssert.NotNull(null)));
    }

    [TestMethod]
    public void Near_uses_a_named_tolerance_and_never_matches_NaN()
    {
        CaseAssert.Near(1.0, 1.05, 0.1);
        CaseAssert.Near(1.0f, 1.05f, 0.1f);

        Assert.AreEqual("Expected <1> within 0.01 but was <1.05>.", Failure(() => CaseAssert.Near(1.0, 1.05, 0.01)));
        Failure(() => CaseAssert.Near(double.NaN, double.NaN, 1.0));
        Failure(() => CaseAssert.Near(1.0f, float.NaN, 1.0f));
    }

    [TestMethod]
    public void SequenceEqual_names_the_first_difference()
    {
        CaseAssert.SequenceEqual(new[] { 1, 2 }, new[] { 1, 2 });

        Assert.AreEqual("Sequences differ at index 1: expected <2> but was <9>.", Failure(() => CaseAssert.SequenceEqual(new[] { 1, 2 }, new[] { 1, 9 })));
        Assert.AreEqual("The actual sequence ended at index 2; expected <3>.", Failure(() => CaseAssert.SequenceEqual(new[] { 1, 2, 3 }, new[] { 1, 2 })));
        Assert.AreEqual("The actual sequence has extra element <3> at index 2.", Failure(() => CaseAssert.SequenceEqual(new[] { 1, 2 }, new[] { 1, 2, 3 })));
    }

    [TestMethod]
    public void Throws_returns_the_exception_and_fails_on_a_different_or_missing_one()
    {
        var thrown = CaseAssert.Throws<ArgumentException>(() => throw new ArgumentNullException("p"));
        Assert.AreEqual("p", ((ArgumentNullException)thrown).ParamName);

        Assert.AreEqual("Expected System.ArgumentException but nothing was thrown.", Failure(() => CaseAssert.Throws<ArgumentException>(() => { })));
        Assert.IsTrue(Failure(() => CaseAssert.Throws<ArgumentException>(() => throw new InvalidOperationException("x"))).StartsWith("Expected System.ArgumentException but was thrown: System.InvalidOperationException: x", StringComparison.Ordinal));
    }
}
