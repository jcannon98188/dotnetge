using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using DotNetGE.Bindings.Sdl3;
using DotNetGE.Hosting;

namespace DotNetGE.Platform.Desktop;

/// <summary>
/// The desktop layer's Audio Sink (ADR 0025): an SDL3 audio device stream that asks a callback for float frames in the mix format, which SDL converts to whatever the
/// device wants. The callback is a static <c>[UnmanagedCallersOnly]</c> function reached through a function pointer, with no delegate, no reflection and no
/// dynamic code in the way, so it runs the same on CoreCLR, NativeAOT and the interpreter (ADR 0033); it allocates nothing and takes no lock. The managed pull
/// it calls is the Software Backend's mixer, whose own pull is allocation-free.
/// </summary>
internal sealed unsafe class SdlAudioSink : IAudioSink
{
    private const uint DefaultPlaybackDevice = 0xFFFFFFFFu;
    private const int ScratchFrames = 2048;

    private readonly int _channels;
    private readonly int _rate;
    private readonly float[] _scratch;
    private readonly Action _released;
    private GCHandle _self;
    private SDL_AudioStream* _stream;
    private IAudioPull? _pull;
    private int _interrupted;
    private int _started;
    private int _faults;
    private long _delivered;
    private bool _disposed;

    private SdlAudioSink(int channels, int rate, Action released)
    {
        _channels = channels;
        _rate = rate;
        _released = released;
        _scratch = GC.AllocateArray<float>(ScratchFrames * channels, pinned: true);
    }

    /// <inheritdoc />
    public int ChannelCount => _channels;

    /// <inheritdoc />
    public int SampleRate => _rate;

    /// <inheritdoc />
    public bool IsOutputDenied => Volatile.Read(ref _interrupted) != 0;

    /// <summary>The frames handed to SDL so far.</summary>
    public long DeliveredFrames => Interlocked.Read(ref _delivered);

    /// <summary>How many times the pull threw (its audio was dropped for that request and silence delivered instead).</summary>
    public int Faults => Volatile.Read(ref _faults);

    /// <summary>
    /// Opens the default playback device as a stream of <paramref name="channels"/> channels of float at <paramref name="rate"/>; the device stays paused until
    /// <see cref="Start"/>. Returns null, with SDL's reason in <paramref name="error"/>, when it cannot be opened. SDL's audio subsystem must be initialised.
    /// </summary>
    public static SdlAudioSink? Open(int channels, int rate, Action released, out string error)
    {
        var sink = new SdlAudioSink(channels, rate, released);
        sink._self = GCHandle.Alloc(sink);
        var spec = new SDL_AudioSpec { format = SDL_AudioFormat.SDL_AUDIO_F32, channels = channels, freq = rate };
        var callback = (nint)(delegate* unmanaged[Cdecl]<void*, SDL_AudioStream*, int, int, void>)&OnStream;
        sink._stream = Sdl3.SDL_OpenAudioDeviceStream(DefaultPlaybackDevice, &spec, callback, (void*)GCHandle.ToIntPtr(sink._self));
        if (sink._stream == null)
        {
            error = Sdl3Loader.LastError();
            sink._self.Free();
            GC.SuppressFinalize(sink);
            return null;
        }

        error = string.Empty;
        return sink;
    }

    /// <inheritdoc />
    public void Start(IAudioPull pull)
    {
        ArgumentNullException.ThrowIfNull(pull);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            throw new InvalidOperationException("The Sink is started already.");
        }

        Volatile.Write(ref _pull, pull);
        if (Volatile.Read(ref _interrupted) == 0)
        {
            Sdl3.SDL_ResumeAudioStreamDevice(_stream);
        }
    }

    /// <summary>
    /// Pauses or resumes the device because the application left or came back to the foreground (ADR 0033). While interrupted the device is not asked for audio
    /// and <see cref="IsOutputDenied"/> is true.
    /// </summary>
    public void SetInterrupted(bool interrupted)
    {
        if (_disposed || (Volatile.Read(ref _interrupted) != 0) == interrupted)
        {
            return;
        }

        Volatile.Write(ref _interrupted, interrupted ? 1 : 0);
        if (Volatile.Read(ref _started) == 0)
        {
            return;
        }

        if (interrupted)
        {
            Sdl3.SDL_PauseAudioStreamDevice(_stream);
        }
        else
        {
            Sdl3.SDL_ResumeAudioStreamDevice(_stream);
        }
    }

    /// <summary>Closes the device and releases the audio subsystem it held. Safe to call twice.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        // Destroying the stream closes the device and waits for a callback in flight, so nothing reaches the pull afterwards.
        Sdl3.SDL_DestroyAudioStream(_stream);
        _stream = null;
        _self.Free();
        _released();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnStream(void* userdata, SDL_AudioStream* stream, int additionalAmount, int totalAmount)
    {
        try
        {
            ((SdlAudioSink)GCHandle.FromIntPtr((nint)userdata).Target!).Fill(stream, additionalAmount);
        }
        catch
        {
            // An exception must not unwind into SDL's audio thread. The request is dropped; the device underruns, which it handles by playing silence.
        }
    }

    private void Fill(SDL_AudioStream* stream, int additionalBytes)
    {
        var frameBytes = _channels * sizeof(float);
        var remaining = additionalBytes / frameBytes;
        var pull = Volatile.Read(ref _pull);
        fixed (float* scratch = _scratch)
        {
            while (remaining > 0)
            {
                var frames = Math.Min(remaining, ScratchFrames);
                var span = new Span<float>(scratch, frames * _channels);
                if (pull is null || Volatile.Read(ref _interrupted) != 0)
                {
                    span.Clear();
                }
                else
                {
                    try
                    {
                        pull.Pull(span, frames);
                    }
                    catch
                    {
                        span.Clear();
                        Interlocked.Increment(ref _faults);
                    }
                }

                if (Sdl3.SDL_PutAudioStreamData(stream, scratch, frames * frameBytes) == 0)
                {
                    return;
                }

                Interlocked.Add(ref _delivered, frames);
                remaining -= frames;
            }
        }
    }
}
