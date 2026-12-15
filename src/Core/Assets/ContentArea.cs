using System;

namespace DotNetGE.Assets;

/// <summary>Where a <see cref="IContentRead"/> is.</summary>
[UnstableApi]
public enum ContentReadStatus
{
    /// <summary>The bytes are not here yet; poll again later.</summary>
    Pending,

    /// <summary>The read finished and <see cref="IContentRead.Data"/> holds the bytes.</summary>
    Complete,

    /// <summary>The read failed and <see cref="IContentRead.Error"/> says why. A failed read is final.</summary>
    Failed,
}

/// <summary>One read of a Content Area in flight (ADR 0017). It is polled from the Game thread and must never block there.</summary>
[UnstableApi]
public interface IContentRead
{
    /// <summary>Checks on the read without blocking. Once it returns <see cref="ContentReadStatus.Complete"/> or <see cref="ContentReadStatus.Failed"/> it keeps returning the same.</summary>
    ContentReadStatus Poll();

    /// <summary>The bytes read; valid once <see cref="Poll"/> returned <see cref="ContentReadStatus.Complete"/>.</summary>
    byte[] Data { get; }

    /// <summary>Why the read failed; valid once <see cref="Poll"/> returned <see cref="ContentReadStatus.Failed"/>.</summary>
    string Error { get; }
}

/// <summary>
/// The read-only store a Game's Content Packs live in (ADR 0017). It is addressed by a path-free name and reads by byte range, asynchronously, because on
/// some platforms (the browser's fetch, a mobile asset bundle) a file can only be read that way. A Platform Layer or a test supplies one; the engine
/// never opens a file path of its own, and games do not write to it.
/// </summary>
[UnstableApi]
public interface IContentArea
{
    /// <summary>
    /// Starts reading <paramref name="length"/> bytes of the file called <paramref name="name"/> from <paramref name="offset"/>, or to the end of the
    /// file when <paramref name="length"/> is negative. It returns at once; the answer comes through the returned read.
    /// </summary>
    IContentRead Read(string name, long offset, int length);
}
