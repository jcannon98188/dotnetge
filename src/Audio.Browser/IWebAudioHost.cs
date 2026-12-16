using System;

namespace DotNetGE.Audio.Browser;

/// <summary>
/// The other end of the WebAudio Backend (ADR 0025): the engine that drives WebAudio nodes, which lives on the browser's main thread because WebAudio is DOM-only,
/// reached from the Game (often in a Worker, ADR 0006) by messages. The browser's host sends messages in order and never blocks; completions come back in a queue
/// the Backend drains. <see cref="BrowserAudioHost"/> is the real one; a test supplies its own.
/// </summary>
[UnstableApi]
public interface IWebAudioHost : IDisposable
{
    /// <summary>Starts a fresh engine that mixes to <paramref name="channels"/> output channels, forgetting every clip and Voice of the one before. The engine reports the Audio Lock state it finds as its first completion.</summary>
    void Open(int channels);

    /// <summary>Hands the engine one message of <see cref="WebAudioProtocol"/>. The host copies it before returning.</summary>
    void Send(ReadOnlySpan<byte> message);

    /// <summary>Copies whole completion records into <paramref name="destination"/> and returns the number of bytes copied, zero when there are none.</summary>
    int Drain(Span<byte> destination);
}
