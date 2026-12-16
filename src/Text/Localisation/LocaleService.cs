using System;
using System.Collections.Generic;
using DotNetGE.Ecs;
using DotNetGE.Text.Localisation;

namespace DotNetGE.Localisation;

/// <summary>What <see cref="LocaleService.Update"/> reports.</summary>
[UnstableApi]
public enum LocaleOutcomeKind
{
    /// <summary>Nothing changed this Frame.</summary>
    None,

    /// <summary>The requested locale is loaded and now current: text resolved from here on is in it.</summary>
    LocaleChanged,

    /// <summary>The requested locale could not be loaded (or is not one the game supports); the previous locale is still current.</summary>
    LocaleChangeFailed,
}

/// <summary>The result of a locale change request, reported once by <see cref="LocaleService.Update"/> at a Frame boundary.</summary>
[UnstableApi]
public readonly struct LocaleOutcome
{
    internal LocaleOutcome(LocaleOutcomeKind kind, string locale, string previous, string message)
    {
        Kind = kind;
        Locale = locale;
        Previous = previous;
        Message = message;
    }

    /// <summary>What happened.</summary>
    public LocaleOutcomeKind Kind { get; }

    /// <summary>The locale that was asked for.</summary>
    public string Locale { get; }

    /// <summary>The locale that was current before.</summary>
    public string Previous { get; }

    /// <summary>For <see cref="LocaleOutcomeKind.LocaleChangeFailed"/>, a sentence saying why; empty otherwise.</summary>
    public string Message { get; }
}

/// <summary>
/// The run-time owner of the current locale (ADR 0024): it picks the game's locale from the platform's preferred locales, resolves a <see cref="StringKey"/> to
/// styled text in it and changes it without a restart. A change is a request: the service loads the new locale's String Tables first and switches only when
/// every one of them is Ready, at the <see cref="Update"/> a Game calls at a Frame boundary, so a half-loaded language is never shown. A failed load leaves the
/// current locale in place. The default locale's tables stay loaded for the life of the service, because a key that a locale lacks falls back to the default's.
/// The service belongs to the Game thread.
/// </summary>
[UnstableApi]
public sealed class LocaleService : IDisposable
{
    private readonly string[] _supported;
    private readonly string _default;
    private readonly IStringTableSource _source;
    private Dictionary<string, StringTable> _defaultTables = new(StringComparer.Ordinal);
    private bool _defaultReady;
    private string _current;
    private Dictionary<string, StringTable> _currentTables = new(StringComparer.Ordinal);
    private string? _pending;
    private string? _rejected;
    private bool _disposed;

    /// <summary>Creates the service and starts loading the default locale and, when it differs, the locale <see cref="Match"/> picks from <paramref name="preferred"/>.</summary>
    /// <param name="supported">The locales of the game (the <c>GameLocales</c> attribute lists them).</param>
    /// <param name="defaultLocale">The default locale, one of <paramref name="supported"/>.</param>
    /// <param name="source">Where the String Tables come from.</param>
    /// <param name="preferred">The platform's preferred locales, most preferred first; null or empty to start in the default locale.</param>
    public LocaleService(IReadOnlyList<string> supported, string defaultLocale, IStringTableSource source, IReadOnlyList<string>? preferred = null)
    {
        ArgumentNullException.ThrowIfNull(supported);
        ArgumentNullException.ThrowIfNull(defaultLocale);
        ArgumentNullException.ThrowIfNull(source);
        _supported = new string[supported.Count];
        for (var i = 0; i < _supported.Length; i++)
        {
            _supported[i] = supported[i];
        }

        if (Array.FindIndex(_supported, s => string.Equals(s, defaultLocale, StringComparison.OrdinalIgnoreCase)) < 0)
        {
            throw new ArgumentException("The default locale '" + defaultLocale + "' is not one of the supported locales.", nameof(defaultLocale));
        }

        _default = defaultLocale;
        _current = defaultLocale;
        _source = source;
        source.Request(_default);
        var first = Match(preferred ?? Array.Empty<string>(), _supported, _default);
        if (!string.Equals(first, _default, StringComparison.Ordinal))
        {
            RequestChange(first);
        }
    }

    /// <summary>The locale text is resolved in now.</summary>
    public string Current => _current;

    /// <summary>The default locale.</summary>
    public string Default => _default;

    /// <summary>The locales of the game.</summary>
    public IReadOnlyList<string> Supported => _supported;

    /// <summary>A number that changes every time <see cref="Current"/> does, so anything derived from resolved text knows when it is stale.</summary>
    public int Generation { get; private set; }

    /// <summary>True when a requested change has not finished yet.</summary>
    public bool IsChanging => _pending is not null || _rejected is not null;

    /// <summary>
    /// Picks the locale to start in: the first of <paramref name="preferred"/> that <paramref name="supported"/> has, comparing whole tags first
    /// (<c>zh-Hant-TW</c>), then with the end cut off (<c>zh-Hant</c>, <c>zh</c>), and last by language alone (<c>pt-BR</c> finds <c>pt-PT</c> when that is all the game has). Tags
    /// compare without regard to case, and <c>_</c> reads as <c>-</c>. Nothing matches: <paramref name="defaultLocale"/>.
    /// </summary>
    public static string Match(IReadOnlyList<string> preferred, IReadOnlyList<string> supported, string defaultLocale)
    {
        ArgumentNullException.ThrowIfNull(preferred);
        ArgumentNullException.ThrowIfNull(supported);
        ArgumentNullException.ThrowIfNull(defaultLocale);
        foreach (var raw in preferred)
        {
            var tag = Normalise(raw);
            while (tag.Length > 0)
            {
                foreach (var candidate in supported)
                {
                    if (string.Equals(Normalise(candidate), tag, StringComparison.OrdinalIgnoreCase))
                    {
                        return candidate;
                    }
                }

                var cut = tag.LastIndexOf('-');
                tag = cut < 0 ? string.Empty : tag.Substring(0, cut);
            }

            var language = Language(Normalise(raw));
            foreach (var candidate in supported)
            {
                if (language.Length > 0 && string.Equals(Language(Normalise(candidate)), language, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate;
                }
            }
        }

        return defaultLocale;
    }

    /// <summary>
    /// Asks to change to <paramref name="locale"/>. The locale's String Tables load; <see cref="Update"/> reports <see cref="LocaleOutcomeKind.LocaleChanged"/> once they are all
    /// Ready, or <see cref="LocaleOutcomeKind.LocaleChangeFailed"/> when a table fails or the locale is not supported. A newer request replaces one that is still loading. Asking
    /// for the locale that is current changes nothing.
    /// </summary>
    public void RequestChange(string locale)
    {
        ArgumentNullException.ThrowIfNull(locale);
        ObjectDisposedException.ThrowIf(_disposed, this);
        CancelPending();
        var match = Array.Find(_supported, s => string.Equals(Normalise(s), Normalise(locale), StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            _rejected = locale;
            return;
        }

        if (string.Equals(match, _current, StringComparison.Ordinal))
        {
            return;
        }

        _pending = match;
        if (!IsDefault(match))
        {
            _source.Request(match);
        }
    }

    // The default locale is held for the life of the service, so a request for it takes no hold of its own.
    private bool IsDefault(string locale) => string.Equals(locale, _default, StringComparison.Ordinal);

    /// <summary>
    /// Finishes what is ready. Call it once per Frame at the Frame boundary, before any text is resolved for the Frame. It returns at most one outcome:
    /// the switch to a requested locale whose tables are all loaded, or the failure of a request.
    /// </summary>
    public LocaleOutcome Update()
    {
        if (!_defaultReady && _source.GetState(_default, out _) == LocaleLoadState.Ready && _source.TryGetTables(_default, out var defaults))
        {
            _defaultTables = Index(defaults);
            _defaultReady = true;
            if (string.Equals(_current, _default, StringComparison.Ordinal))
            {
                _currentTables = _defaultTables;
            }
        }

        if (_rejected is { } rejected)
        {
            _rejected = null;
            return new LocaleOutcome(LocaleOutcomeKind.LocaleChangeFailed, rejected, _current, "the locale '" + rejected + "' is not one of the game's locales (" + string.Join(", ", _supported) + ")");
        }

        if (_pending is not { } pending)
        {
            return default;
        }

        switch (_source.GetState(pending, out var failure))
        {
            case LocaleLoadState.Failed:
                _pending = null;
                if (!IsDefault(pending))
                {
                    _source.Release(pending);
                }

                return new LocaleOutcome(LocaleOutcomeKind.LocaleChangeFailed, pending, _current, failure);
            case LocaleLoadState.Ready when _defaultReady && _source.TryGetTables(pending, out var tables):
                var previous = _current;
                if (!IsDefault(previous))
                {
                    _source.Release(previous);
                }

                _pending = null;
                _current = pending;
                _currentTables = Index(tables);
                Generation++;
                return new LocaleOutcome(LocaleOutcomeKind.LocaleChanged, pending, previous, string.Empty);
            default:
                return default;
        }
    }

    /// <summary>
    /// Resolves <paramref name="key"/> in the current locale: the message formatted with <paramref name="arguments"/> (strings, numbers) and its markup as spans. A key the current
    /// locale lacks resolves in the default locale; one that neither has resolves to <c>[table:key]</c>, so a missing string is visible and never an exception.
    /// </summary>
    public TextValue Resolve(StringKey key, IReadOnlyDictionary<string, object?>? arguments = null) => Resolve(key, arguments, out _);

    /// <summary>As the overload without <paramref name="problems"/>, which also lists what the message or its markup got wrong (an unknown markup name, a missing argument).</summary>
    public TextValue Resolve(StringKey key, IReadOnlyDictionary<string, object?>? arguments, out IReadOnlyList<string> problems)
    {
        var found = new List<string>();
        problems = found;
        arguments ??= EmptyArguments;
        if (TryFormat(_currentTables, _current, key, arguments, found, out var value) || (!ReferenceEquals(_currentTables, _defaultTables) && TryFormat(_defaultTables, _default, key, arguments, found, out value)))
        {
            return value;
        }

        found.Add("the key '" + key.Table + ":" + key.Key + "' has no message in '" + _current + "' or in the default locale '" + _default + "'");
        return new TextValue("[" + key.Table + ":" + key.Key + "]");
    }

    /// <summary>Gives back the holds on the String Tables.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelPending();
        if (!IsDefault(_current))
        {
            _source.Release(_current);
        }

        _source.Release(_default);
    }

    private static readonly IReadOnlyDictionary<string, object?> EmptyArguments = new Dictionary<string, object?>();

    private static bool TryFormat(Dictionary<string, StringTable> tables, string locale, StringKey key, IReadOnlyDictionary<string, object?> arguments, List<string> problems, out TextValue value)
    {
        if (tables.TryGetValue(key.Table, out var table) && table.TryGetMessage(key.Id, out var message))
        {
            var result = Mf2Formatter.Format(message, locale, arguments);
            foreach (var error in result.Errors)
            {
                problems.Add("the message '" + key.Table + ":" + key.Key + "' (" + locale + ") reported " + error);
            }

            value = new TextValue(result.Text, MarkupSpans.Map(result.Markup, problems));
            return true;
        }

        value = null!;
        return false;
    }

    private void CancelPending()
    {
        if (_pending is { } pending)
        {
            _pending = null;
            if (!IsDefault(pending))
            {
                _source.Release(pending);
            }
        }

        _rejected = null;
    }

    private static Dictionary<string, StringTable> Index(IReadOnlyList<StringTable> tables)
    {
        var index = new Dictionary<string, StringTable>(tables.Count, StringComparer.Ordinal);
        foreach (var table in tables)
        {
            index[table.Table] = table;
        }

        return index;
    }

    private static string Normalise(string tag) => tag.Replace('_', '-');

    private static string Language(string tag)
    {
        var cut = tag.IndexOf('-');
        return cut < 0 ? tag : tag.Substring(0, cut);
    }
}
