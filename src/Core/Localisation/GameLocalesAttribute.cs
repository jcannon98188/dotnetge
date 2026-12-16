using System;

namespace DotNetGE.Localisation;

/// <summary>
/// Declares the locales a Game supports (ADR 0024), as in <c>[assembly: GameLocales("en", "fr", "ja", Default = "en")]</c>. The default locale defines the
/// key set of the String Tables: the catalogue generator makes a key of the default locale a typed member, reports a key that only another locale has as an
/// error, and reports a key a locale lacks as a warning. At run time the Game matches the platform's preferred locales against this list.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class GameLocalesAttribute : Attribute
{
    /// <summary>Declares the supported <paramref name="locales"/> as BCP 47 tags.</summary>
    public GameLocalesAttribute(params string[] locales)
    {
        ArgumentNullException.ThrowIfNull(locales);
        Locales = locales;
    }

    /// <summary>The supported locales, most important first.</summary>
    public string[] Locales { get; }

    /// <summary>The default locale: it defines the key set and is the fallback when no preferred locale matches. When null, the first of <see cref="Locales"/>.</summary>
    public string? Default { get; set; }
}
