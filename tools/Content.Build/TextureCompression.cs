using System;

namespace DotNetGE.Content.Build;

/// <summary>
/// The block format a Target Profile bakes its textures into (ADR 0023, ADR 0033): exactly one per profile, never two (no dual bake). It is an open set, so a
/// name the baker does not know is representable and is reported by the bake as a diagnostic rather than being unrepresentable. The default value is
/// <see cref="BC"/>, the Launcher's default.
/// </summary>
public readonly struct TextureCompression : IEquatable<TextureCompression>
{
    private readonly string? _name;

    /// <summary>Names a texture compression. The known names are <c>BC</c>, <c>ASTC</c>, <c>ETC2</c> and <c>None</c>; use <see cref="Parse"/> to match them without regard to case.</summary>
    public TextureCompression(string name)
    {
        _name = name ?? throw new ArgumentNullException(nameof(name));
    }

    /// <summary>The BC family (BC7, BC5, BC4 and BC6H): the desktop and browser format, and the default.</summary>
    public static TextureCompression BC => new TextureCompression("BC");

    /// <summary>ASTC, for mobile. It has no encoder yet (ADR 0033), so a Target Profile selecting it fails the bake.</summary>
    public static TextureCompression Astc => new TextureCompression("ASTC");

    /// <summary>ETC2, for older mobile. It has no encoder yet (ADR 0033), so a Target Profile selecting it fails the bake.</summary>
    public static TextureCompression Etc2 => new TextureCompression("ETC2");

    /// <summary>No compression: textures stay RGBA8 with their mip chains.</summary>
    public static TextureCompression None => new TextureCompression("None");

    /// <summary>The name, such as <c>BC</c>.</summary>
    public string Name => _name ?? "BC";

    /// <summary>True when the baker knows the name: BC, ASTC, ETC2 or None.</summary>
    public bool IsKnown => IsOneOf(BC) || IsOneOf(Astc) || IsOneOf(Etc2) || IsOneOf(None);

    /// <summary>True when the baker has an encoder for it: BC and None. ASTC and ETC2 are known and deferred.</summary>
    public bool HasEncoder => IsOneOf(BC) || IsOneOf(None);

    /// <summary>The value for <paramref name="name"/>, using the canonical spelling when it matches a known name without regard to case.</summary>
    public static TextureCompression Parse(string name)
    {
        if (name is null)
        {
            throw new ArgumentNullException(nameof(name));
        }

        foreach (var known in new[] { BC, Astc, Etc2, None })
        {
            if (string.Equals(known.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return known;
            }
        }

        return new TextureCompression(name);
    }

    /// <inheritdoc />
    public bool Equals(TextureCompression other) => string.Equals(Name, other.Name, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is TextureCompression other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Name);

    /// <inheritdoc />
    public override string ToString() => Name;

    /// <summary>Equality.</summary>
    public static bool operator ==(TextureCompression left, TextureCompression right) => left.Equals(right);

    /// <summary>Inequality.</summary>
    public static bool operator !=(TextureCompression left, TextureCompression right) => !left.Equals(right);

    private bool IsOneOf(TextureCompression known) => string.Equals(Name, known.Name, StringComparison.Ordinal);
}
