namespace DotNetGE.Hosting;

/// <summary>
/// The two named places a Platform Layer offers for a game's own data (ADR 0016): user data (saves and settings) and cache (data the Game can
/// rebuild). Each holds named blobs, read and written asynchronously through <see cref="PlatformService"/>, with no file paths. Append-only.
/// </summary>
[UnstableApi]
public enum StorageArea
{
    /// <summary>Saves and settings.</summary>
    UserData = 0,

    /// <summary>Data the Game can recreate; a platform may clear it.</summary>
    Cache = 1,
}

/// <summary>How a Storage request ended, carried in the <c>B</c> word of a <see cref="InputEventKind.StorageWriteCompleted"/> or <see cref="InputEventKind.StorageReadCompleted"/> event. Append-only.</summary>
[UnstableApi]
public enum StorageStatus
{
    /// <summary>The write is durable, or the read found the blob.</summary>
    Ok = 0,

    /// <summary>The platform could not do it (out of space, no permission). A failed write left the previous content whole.</summary>
    Failed = 1,

    /// <summary>A read found no blob of that name.</summary>
    NotFound = 2,
}
