using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace DotNetGE.Testing.Cases;

/// <summary>Thrown by <see cref="Assert"/> when a check fails. The runner reports it as a failed Case with just the message.</summary>
public sealed class CaseAssertionException : Exception
{
    /// <summary>Creates the exception with the failure message.</summary>
    public CaseAssertionException(string message)
        : base(message)
    {
    }
}

/// <summary>Thrown by <see cref="Assert.Skip"/> (and by <see cref="OracleCache"/> on a developer machine) to end a Case as skipped, with the reason, instead of failed.</summary>
public sealed class CaseSkippedException : Exception
{
    /// <summary>Creates the exception with the reason the Case was skipped.</summary>
    public CaseSkippedException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// The engine's own small assertion API (ADR 0020). No expression trees and no reflection, so it runs on NativeAOT and
/// Mono WASM. Every approximate comparison names its tolerance at the call site.
/// </summary>
public static class Assert
{
    /// <summary>Fails the Case unconditionally.</summary>
    public static void Fail(string message) => throw new CaseAssertionException(message);

    /// <summary>Ends the Case as skipped, with <paramref name="reason"/>, for a precondition the host lacks that is not a declared capability.</summary>
    public static void Skip(string reason) => throw new CaseSkippedException(reason);

    /// <summary>Passes when <paramref name="condition"/> is true.</summary>
    public static void True(bool condition, string? message = null, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition)
        {
            Fail(message ?? $"Expected {expression} to be true.");
        }
    }

    /// <summary>Passes when <paramref name="condition"/> is false.</summary>
    public static void False(bool condition, string? message = null, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (condition)
        {
            Fail(message ?? $"Expected {expression} to be false.");
        }
    }

    /// <summary>Passes when the values are equal under the default equality comparer for <typeparamref name="T"/>.</summary>
    public static void Equal<T>(T expected, T actual, string? message = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            Fail(Prefix(message) + $"Expected <{expected}> but was <{actual}>.");
        }
    }

    /// <summary>Passes when the values are not equal under the default equality comparer for <typeparamref name="T"/>.</summary>
    public static void NotEqual<T>(T notExpected, T actual, string? message = null)
    {
        if (EqualityComparer<T>.Default.Equals(notExpected, actual))
        {
            Fail(Prefix(message) + $"Expected a value other than <{notExpected}>.");
        }
    }

    /// <summary>Passes when the value is null.</summary>
    public static void Null(object? value, string? message = null)
    {
        if (value is not null)
        {
            Fail(Prefix(message) + $"Expected null but was <{value}>.");
        }
    }

    /// <summary>Passes when the value is not null.</summary>
    public static void NotNull(object? value, string? message = null)
    {
        if (value is null)
        {
            Fail(Prefix(message) + "Expected a non-null value.");
        }
    }

    /// <summary>Passes when <paramref name="actual"/> is within <paramref name="tolerance"/> of <paramref name="expected"/>. NaN never matches.</summary>
    public static void Near(double expected, double actual, double tolerance, string? message = null)
    {
        if (!(Math.Abs(expected - actual) <= tolerance))
        {
            Fail(Prefix(message) + $"Expected <{expected}> within {tolerance} but was <{actual}>.");
        }
    }

    /// <summary>Passes when <paramref name="actual"/> is within <paramref name="tolerance"/> of <paramref name="expected"/>. NaN never matches.</summary>
    public static void Near(float expected, float actual, float tolerance, string? message = null)
    {
        if (!(MathF.Abs(expected - actual) <= tolerance))
        {
            Fail(Prefix(message) + $"Expected <{expected}> within {tolerance} but was <{actual}>.");
        }
    }

    /// <summary>Passes when both sequences have the same elements in the same order.</summary>
    public static void SequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual, string? message = null)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);
        var comparer = EqualityComparer<T>.Default;
        using var e = expected.GetEnumerator();
        using var a = actual.GetEnumerator();
        for (var index = 0; ; index++)
        {
            var hasExpected = e.MoveNext();
            var hasActual = a.MoveNext();
            if (!hasExpected && !hasActual)
            {
                return;
            }

            if (!hasExpected)
            {
                Fail(Prefix(message) + $"The actual sequence has extra element <{a.Current}> at index {index}.");
            }

            if (!hasActual)
            {
                Fail(Prefix(message) + $"The actual sequence ended at index {index}; expected <{e.Current}>.");
            }

            if (!comparer.Equals(e.Current, a.Current))
            {
                Fail(Prefix(message) + $"Sequences differ at index {index}: expected <{e.Current}> but was <{a.Current}>.");
            }
        }
    }

    /// <summary>Passes when <paramref name="action"/> throws exactly <typeparamref name="TException"/> or a type derived from it, and returns it.</summary>
    public static TException Throws<TException>(Action action)
        where TException : Exception
    {
        ArgumentNullException.ThrowIfNull(action);
        try
        {
            action();
        }
        catch (TException expected)
        {
            return expected;
        }
        catch (Exception other)
        {
            Fail($"Expected {typeof(TException)} but was thrown: {CaseRunner.Describe(other)}");
        }

        Fail($"Expected {typeof(TException)} but nothing was thrown.");
        return null!;
    }

    private static string Prefix(string? message) => message is null ? string.Empty : message + " ";
}
