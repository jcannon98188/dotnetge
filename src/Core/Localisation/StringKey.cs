using System;

namespace DotNetGE.Localisation;

/// <summary>
/// A typed reference to one message of a String Table (ADR 0024): the table, the dotted key and the 64-bit id that is the hash of both. The generated
/// <c>Strings</c> catalogue holds one per key of the default locale, so naming a key that is not in the String Table is a compile error. A key carries no
/// text and no locale: the text is resolved for the current locale when it is laid out.
/// </summary>
public readonly struct StringKey : IEquatable<StringKey>
{
    /// <summary>Creates a key. The catalogue does this for every key of the default locale; game code rarely needs to.</summary>
    /// <exception cref="ArgumentException">The table or the key is empty, or the key is not dotted segments of letters, digits, '_' and '-'.</exception>
    public StringKey(string table, string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(table);
        ArgumentNullException.ThrowIfNull(key);
        var problem = StringIdentity.ValidateKey(key);
        if (problem is not null)
        {
            throw new ArgumentException(problem, nameof(key));
        }

        Table = table;
        Key = key;
        Id = StringIdentity.Hash(table, key);
    }

    /// <summary>The table name: the content path of its files without the locale and extension, as in <c>ui/menu</c>.</summary>
    public string Table { get; }

    /// <summary>The dotted key, as in <c>menu.start</c>.</summary>
    public string Key { get; }

    /// <summary>The 64-bit id: the hash of the table and the key. A baked String Table stores ids, not key text.</summary>
    public ulong Id { get; }

    /// <summary>True for the default value, which names no key.</summary>
    public bool IsNone => Table is null;

    /// <inheritdoc />
    public bool Equals(StringKey other) => Id == other.Id && string.Equals(Table, other.Table, StringComparison.Ordinal) && string.Equals(Key, other.Key, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is StringKey other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Id.GetHashCode();

    /// <inheritdoc />
    public override string ToString() => Table is null ? "(none)" : Table + ":" + Key;

    /// <summary>True when both name the same key.</summary>
    public static bool operator ==(StringKey left, StringKey right) => left.Equals(right);

    /// <summary>True when they name different keys.</summary>
    public static bool operator !=(StringKey left, StringKey right) => !left.Equals(right);
}
