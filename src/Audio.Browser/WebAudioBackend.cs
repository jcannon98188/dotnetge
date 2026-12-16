using System;

namespace DotNetGE.Audio.Browser;

/// <summary>
/// The browser's Audio Backend (ADR 0025): it mixes nothing itself. Each Voice is a WebAudio source node with a gain per output channel in the engine on the page
/// (<c>js/audio-engine.mjs</c>), which the browser mixes on its own audio thread, so a stall of the Game in its Worker cannot underrun the output. The Backend
/// turns the Audio Service's calls into the messages of <see cref="WebAudioProtocol"/> and brings the engine's answers, Voice completions and the Audio Lock, back
/// into <see cref="Completions"/>. The browser keeps its <c>AudioContext</c> suspended until a user gesture; the engine reports that as a lock, and a locked context
/// is never a start-up failure (ADR 0025, ADR 0033). Everything here runs on the Game's thread: the completion queue's one producer is whoever calls
/// <see cref="Submit"/> or <see cref="Poll"/>.
/// </summary>
[UnstableApi]
public sealed class WebAudioBackend : IAudioBackend
{
    private readonly IWebAudioHost _host;
    private readonly byte[] _completions = new byte[WebAudioProtocol.CompletionSize * 32];
    private byte[] _scratch = new byte[WebAudioProtocol.CommandsSize(64)];
    private bool _disposed;

    /// <summary>Creates a Backend over <paramref name="host"/>, which starts a fresh engine mixing to <paramref name="layout"/>. The Backend takes ownership of the host.</summary>
    public WebAudioBackend(IWebAudioHost host, AudioLayout layout = AudioLayout.Stereo)
    {
        ArgumentNullException.ThrowIfNull(host);
        Layout = layout;
        _host = host;
        Completions = new AudioCompletionQueue();
        host.Open(AudioFormat.ChannelCount(layout));
    }

    /// <inheritdoc />
    public AudioLayout Layout { get; }

    /// <inheritdoc />
    public AudioCompletionQueue Completions { get; }

    /// <inheritdoc />
    public void AddClip(int clip, AudioClip data)
    {
        ArgumentNullException.ThrowIfNull(data);
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureScratch(WebAudioProtocol.AddClipSize(data));
        _host.Send(_scratch.AsSpan(0, WebAudioProtocol.WriteAddClip(_scratch, clip, data)));
    }

    /// <inheritdoc />
    public void RemoveClip(int clip)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureScratch(WebAudioProtocol.RemoveClipSize);
        _host.Send(_scratch.AsSpan(0, WebAudioProtocol.WriteRemoveClip(_scratch, clip)));
    }

    /// <inheritdoc />
    public void Submit(ReadOnlySpan<AudioCommand> commands, long ticks)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!commands.IsEmpty)
        {
            var size = WebAudioProtocol.CommandsSize(commands.Length);
            EnsureScratch(size);
            var written = WebAudioProtocol.WriteCommands(_scratch, commands, ticks);
            _host.Send(_scratch.AsSpan(0, written));
        }

        Poll();
    }

    /// <summary>
    /// Moves what the engine has reported since the last call into <see cref="Completions"/>. <see cref="Submit"/> does this each Frame; a caller that wants the answers
    /// sooner (a test waiting for the Audio Lock to lift) calls it itself.
    /// </summary>
    public void Poll()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int bytes;
        while ((bytes = _host.Drain(_completions)) > 0)
        {
            for (var at = 0; at + WebAudioProtocol.CompletionSize <= bytes; at += WebAudioProtocol.CompletionSize)
            {
                if (WebAudioProtocol.TryReadCompletion(_completions.AsSpan(at, WebAudioProtocol.CompletionSize), out var completion))
                {
                    Completions.TryEnqueue(in completion);
                }
            }
        }
    }

    /// <summary>Stops the engine and releases the host.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _host.Dispose();
    }

    private void EnsureScratch(int size)
    {
        if (_scratch.Length < size)
        {
            _scratch = new byte[Math.Max(size, _scratch.Length * 2)];
        }
    }
}
