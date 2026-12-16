using System;
using System.Collections.Generic;

namespace DotNetGE.Localisation;

/// <summary>
/// An <see cref="IStringTableSource"/> over tables already in memory, whose loading the caller steps by hand: a locale is Ready, Pending or Failed as the
/// caller says. It lets the Cases (and a headless tool) drive a locale change through every state without an Asset Service.
/// </summary>
internal sealed class MemoryStringTableSource : IStringTableSource
{
    private readonly Dictionary<string, Entry> _locales = new(StringComparer.Ordinal);

    /// <summary>Adds a table; its locale is Ready until <see cref="SetState"/> says otherwise.</summary>
    public void Add(StringTable table)
    {
        Of(table.Locale).Tables.Add(table);
    }

    /// <summary>Puts a locale in a state, with <paramref name="failure"/> as the reason for <see cref="LocaleLoadState.Failed"/>.</summary>
    public void SetState(string locale, LocaleLoadState state, string failure = "")
    {
        var entry = Of(locale);
        entry.State = state;
        entry.Failure = failure;
    }

    /// <summary>How many holds of a locale are outstanding (requests minus releases).</summary>
    public int Holds(string locale) => _locales.TryGetValue(locale, out var entry) ? entry.Holds : 0;

    /// <inheritdoc />
    public void Request(string locale) => Of(locale).Holds++;

    /// <inheritdoc />
    public LocaleLoadState GetState(string locale, out string failure)
    {
        var entry = Of(locale);
        failure = entry.Failure;
        return entry.State;
    }

    /// <inheritdoc />
    public bool TryGetTables(string locale, out IReadOnlyList<StringTable> tables)
    {
        var entry = Of(locale);
        tables = entry.Tables;
        return entry.State == LocaleLoadState.Ready;
    }

    /// <inheritdoc />
    public void Release(string locale) => Of(locale).Holds--;

    private Entry Of(string locale)
    {
        if (!_locales.TryGetValue(locale, out var entry))
        {
            _locales[locale] = entry = new Entry();
        }

        return entry;
    }

    private sealed class Entry
    {
        public List<StringTable> Tables { get; } = [];

        public LocaleLoadState State { get; set; } = LocaleLoadState.Ready;

        public string Failure { get; set; } = string.Empty;

        public int Holds { get; set; }
    }
}
