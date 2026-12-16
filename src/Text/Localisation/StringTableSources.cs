using System;
using System.Collections.Generic;
using DotNetGE.Assets;

namespace DotNetGE.Localisation;

/// <summary>Where the String Tables of one locale are in their loading.</summary>
[UnstableApi]
public enum LocaleLoadState
{
    /// <summary>The tables are being read or have not been asked for yet.</summary>
    Pending,

    /// <summary>Every table of the locale is loaded.</summary>
    Ready,

    /// <summary>A table of the locale could not be loaded; the source says why.</summary>
    Failed,
}

/// <summary>
/// Where a <see cref="LocaleService"/> gets the String Tables of a locale (ADR 0024). The locale's files are loaded together: a locale is Ready only when every
/// one of its tables is, which is what lets a locale change switch at one Frame boundary and never show half a language. A source is polled from the Game
/// thread and never blocks.
/// </summary>
[UnstableApi]
public interface IStringTableSource
{
    /// <summary>Starts loading the tables of <paramref name="locale"/> and holds them. Each call is balanced by one <see cref="Release"/>.</summary>
    void Request(string locale);

    /// <summary>Where the tables of <paramref name="locale"/> are. <paramref name="failure"/> says why when the state is <see cref="LocaleLoadState.Failed"/>.</summary>
    LocaleLoadState GetState(string locale, out string failure);

    /// <summary>The loaded tables of <paramref name="locale"/>; false unless the locale is <see cref="LocaleLoadState.Ready"/>.</summary>
    bool TryGetTables(string locale, out IReadOnlyList<StringTable> tables);

    /// <summary>Gives back one hold of <see cref="Request"/>; a locale nobody holds may be unloaded.</summary>
    void Release(string locale);
}

/// <summary>
/// An <see cref="IStringTableSource"/> over the Asset Service: each locale's tables are the <c>strings</c> Assets named by their paths, such as
/// <c>ui.en.strings</c> and <c>dialogue/intro.fr.strings</c>. The locale is read from the path's file name, the same way the String catalogue generator reads it.
/// </summary>
[UnstableApi]
public sealed class AssetStringTableSource : IStringTableSource
{
    private readonly AssetService _assets;
    private readonly Dictionary<string, List<AssetRef<StringTable>>> _byLocale = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Creates a source over the String Table Assets at <paramref name="paths"/> (relative to the content folder). The loader for <c>strings</c> must be registered on <paramref name="assets"/>.</summary>
    /// <exception cref="ArgumentException">A path is not named <c>table.locale.strings</c>.</exception>
    public AssetStringTableSource(AssetService assets, IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(paths);
        _assets = assets;
        foreach (var path in paths)
        {
            if (!StringIdentity.TrySplitPath(path, out _, out var locale))
            {
                throw new ArgumentException("The path '" + path + "' is not a String Table: name it table.locale.strings.", nameof(paths));
            }

            if (!_byLocale.TryGetValue(locale, out var list))
            {
                _byLocale[locale] = list = [];
            }

            list.Add(new AssetRef<StringTable>(AssetId.FromPath(path)));
        }
    }

    /// <inheritdoc />
    public void Request(string locale)
    {
        if (_byLocale.TryGetValue(locale, out var refs))
        {
            foreach (var reference in refs)
            {
                _assets.Load(reference);
            }
        }
    }

    /// <inheritdoc />
    public LocaleLoadState GetState(string locale, out string failure)
    {
        failure = string.Empty;
        if (!_byLocale.TryGetValue(locale, out var refs) || refs.Count == 0)
        {
            failure = "no String Tables are known for the locale '" + locale + "'";
            return LocaleLoadState.Failed;
        }

        var ready = true;
        foreach (var reference in refs)
        {
            var status = _assets.GetStatus(reference);
            if (status.State == AssetState.Failed)
            {
                failure = "the String Table " + reference.Id + " failed to load: " + status.Message;
                return LocaleLoadState.Failed;
            }

            ready &= status.State == AssetState.Ready;
        }

        return ready ? LocaleLoadState.Ready : LocaleLoadState.Pending;
    }

    /// <inheritdoc />
    public bool TryGetTables(string locale, out IReadOnlyList<StringTable> tables)
    {
        tables = Array.Empty<StringTable>();
        if (!_byLocale.TryGetValue(locale, out var refs))
        {
            return false;
        }

        var found = new List<StringTable>(refs.Count);
        foreach (var reference in refs)
        {
            if (!_assets.TryGet(reference, out var table) || table is null)
            {
                return false;
            }

            found.Add(table);
        }

        tables = found;
        return true;
    }

    /// <inheritdoc />
    public void Release(string locale)
    {
        if (_byLocale.TryGetValue(locale, out var refs))
        {
            foreach (var reference in refs)
            {
                _assets.Unload(reference);
            }
        }
    }
}
