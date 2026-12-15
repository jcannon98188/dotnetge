using System;

namespace DotNetGE.Assets;

/// <summary>
/// The stable 64-bit identity of an Asset (ADR 0017): a hash of its normalised source path, plus a fragment for a Sub-asset (ADR 0023). It is the same
/// in code, in Scenes, in Snapshots and over the network, so it is a plain value: no runtime slot or pointer.
/// </summary>
public readonly struct AssetId : IEquatable<AssetId>, IComparable<AssetId>
{
    /// <summary>Wraps a raw id, as the generated catalog and the baker do.</summary>
    public AssetId(ulong value)
    {
        Value = value;
    }

    /// <summary>The 64-bit hash.</summary>
    public ulong Value { get; }

    /// <summary>True for the default value, which names no Asset.</summary>
    public bool IsNull => Value == 0;

    /// <summary>
    /// The id of the Asset at <paramref name="path"/> (any path form <see cref="AssetPaths.Normalize"/> accepts), or of its Sub-asset
    /// <paramref name="fragment"/>. Game code names Assets through the generated catalog and not through this; it exists for tools and tests.
    /// </summary>
    public static AssetId FromPath(string path, string? fragment = null) => new(AssetIdentity.Hash(AssetIdentity.Normalize(path), fragment));

    /// <inheritdoc />
    public bool Equals(AssetId other) => Value == other.Value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is AssetId other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Value.GetHashCode();

    /// <inheritdoc />
    public int CompareTo(AssetId other) => Value.CompareTo(other.Value);

    /// <summary>The id as <c>0x</c> and 16 hex digits.</summary>
    public override string ToString() => "0x" + Value.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Equality.</summary>
    public static bool operator ==(AssetId left, AssetId right) => left.Value == right.Value;

    /// <summary>Inequality.</summary>
    public static bool operator !=(AssetId left, AssetId right) => left.Value != right.Value;
}

/// <summary>
/// A typed reference to an Asset, the only thing a Component, Scene or Snapshot holds to point at one (ADR 0017): just the <see cref="AssetId"/>,
/// so it is blittable and survives a snapshot, a network message and a rebuild. <typeparamref name="T"/> is the runtime type of the loaded Asset; it
/// exists only to make a wrong type a compile error, so an <c>AssetRef&lt;Texture&gt;</c> cannot stand in for an <c>AssetRef&lt;Sound&gt;</c>.
/// </summary>
/// <typeparam name="T">The runtime type the Asset loads as.</typeparam>
public readonly struct AssetRef<T> : IEquatable<AssetRef<T>>
    where T : class
{
    /// <summary>Wraps an id. The generated catalog does this; game code takes references from the catalog.</summary>
    public AssetRef(AssetId id)
    {
        Id = id;
    }

    /// <summary>The Asset's id.</summary>
    public AssetId Id { get; }

    /// <summary>True for the default value, which refers to nothing.</summary>
    public bool IsNull => Id.IsNull;

    /// <inheritdoc />
    public bool Equals(AssetRef<T> other) => Id == other.Id;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is AssetRef<T> other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Id.GetHashCode();

    /// <inheritdoc />
    public override string ToString() => Id.ToString();

    /// <summary>Equality.</summary>
    public static bool operator ==(AssetRef<T> left, AssetRef<T> right) => left.Id == right.Id;

    /// <summary>Inequality.</summary>
    public static bool operator !=(AssetRef<T> left, AssetRef<T> right) => left.Id != right.Id;
}

/// <summary>A reference to a named Asset Set (ADR 0017), such as the one the build derives from <c>level1.set</c>; the generated catalog emits one typed constant per Set.</summary>
public readonly struct AssetSetRef : IEquatable<AssetSetRef>
{
    /// <summary>Wraps the id of a Set, which is the Asset Id of its <c>.set</c> file's path.</summary>
    public AssetSetRef(AssetId id)
    {
        Id = id;
    }

    /// <summary>The id of the Set.</summary>
    public AssetId Id { get; }

    /// <inheritdoc />
    public bool Equals(AssetSetRef other) => Id == other.Id;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is AssetSetRef other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Id.GetHashCode();

    /// <inheritdoc />
    public override string ToString() => Id.ToString();

    /// <summary>Equality.</summary>
    public static bool operator ==(AssetSetRef left, AssetSetRef right) => left.Id == right.Id;

    /// <summary>Inequality.</summary>
    public static bool operator !=(AssetSetRef left, AssetSetRef right) => left.Id != right.Id;
}
