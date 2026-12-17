using System;
using System.Collections.Generic;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Ecs;
using DotNetGE.Hosting;

namespace DotNetGE.Audio;

/// <summary>A handle to a playing sound (ADR 0025): a generational value, so a handle to a Voice that has finished or was stopped is simply no longer playing and is never mistaken for a later Voice.</summary>
[UnstableApi]
public readonly struct Voice : IEquatable<Voice>
{
    internal Voice(ulong value)
    {
        Value = value;
    }

    /// <summary>The handle that refers to no Voice, which <see cref="AudioService.Play"/> returns when it plays nothing.</summary>
    public static Voice None => default;

    /// <summary>The handle's value; it is also the number a Backend knows the Voice by.</summary>
    public ulong Value { get; }

    /// <summary>True for <see cref="None"/>.</summary>
    public bool IsNone => Value == 0;

    /// <inheritdoc />
    public bool Equals(Voice other) => Value == other.Value;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is Voice other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Value.GetHashCode();

    /// <inheritdoc />
    public override string ToString() => IsNone ? "Voice(none)" : "Voice(" + Value.ToString("x", System.Globalization.CultureInfo.InvariantCulture) + ")";

    /// <summary>Whether two handles are the same.</summary>
    public static bool operator ==(Voice left, Voice right) => left.Equals(right);

    /// <summary>Whether two handles differ.</summary>
    public static bool operator !=(Voice left, Voice right) => !left.Equals(right);
}

/// <summary>How <see cref="AudioService.Play"/> plays a clip. Start from <see cref="Default"/> and change what differs.</summary>
[UnstableApi]
public struct PlayParameters
{
    /// <summary>The name of the Bus to play into in the service's <see cref="Mixer"/>; <see langword="null"/> for the master.</summary>
    public string? Bus;

    /// <summary>The linear gain.</summary>
    public float Gain;

    /// <summary>The playback rate as a multiple of the clip's own.</summary>
    public float Pitch;

    /// <summary>Whether the sound loops until stopped.</summary>
    public bool Loop;

    /// <summary>For a non-spatial sound: -1 (left) to 1 (right).</summary>
    public float Pan;

    /// <summary>Whether the sound is positioned at <see cref="Position"/> and panned and attenuated against the listener.</summary>
    public bool Spatial;

    /// <summary>Where the sound is, when <see cref="Spatial"/>.</summary>
    public Vector3 Position;

    /// <summary>For a spatial sound: the distance up to which the gain is 1.</summary>
    public float MinDistance;

    /// <summary>For a spatial sound: the distance beyond which the gain stops falling.</summary>
    public float MaxDistance;

    /// <summary>For a spatial sound: how fast the gain falls between the two distances; 1 is the inverse-distance law.</summary>
    public float Rolloff;

    /// <summary>When the service is full the lowest priority is stolen first; a new sound that is lower than everything playing is dropped.</summary>
    public int Priority;

    /// <summary>Full gain and natural rate, centred, not looping, into the master Bus, with a spatial range of 1 to 50 units.</summary>
    public static PlayParameters Default => new() { Gain = 1f, Pitch = 1f, MinDistance = 1f, MaxDistance = 50f, Rolloff = 1f };
}

/// <summary>Settings of an <see cref="AudioService"/>.</summary>
[UnstableApi]
public sealed class AudioOptions
{
    /// <summary>The most Voices the service plays at once; the lowest priority is stolen beyond that. The default is 64.</summary>
    public int MaxVoices { get; set; } = 64;

    /// <summary>The strength of the Doppler shift: 0 turns it off (the default), 1 is the physical shift, and values between scale it.</summary>
    public float DopplerFactor { get; set; }

    /// <summary>While the Audio Lock holds, a one-shot older than this when the lock lifts is dropped (ADR 0025). Looping sounds are held and start at the unlock. The default is 250 ms.</summary>
    public TimeSpan LockedOneShotMaxAge { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>The Mixer to start with; <see cref="Mixer.Default"/> when <see langword="null"/>.</summary>
    public Mixer? Mixer { get; set; }

    /// <summary>
    /// The most frames the service decodes for all its playing Audio Streams in one Frame (ADR 0025), so that streaming has a bounded cost in the Frame. A stream decodes a
    /// unit (a FLAC frame or an Ogg page of Vorbis packets, a few thousand frames at most) whole, so a Frame can decode one unit more than this. The default is 8192.
    /// </summary>
    public int StreamDecodeFramesPerFrame { get; set; } = 8192;

    /// <summary>How many seconds of decoded audio a stream keeps ahead of the speakers. The default is 2 seconds.</summary>
    public double StreamLookaheadSeconds { get; set; } = 2.0;

    /// <summary>How many bytes of a stream's file one read of the Content Area asks for. The default is 32768.</summary>
    public int StreamReadChunkBytes { get; set; } = 32768;
}

/// <summary>What an <see cref="AudioEvent"/> reports.</summary>
[UnstableApi]
public enum AudioEventKind
{
    /// <summary>A non-looping Voice played to its end.</summary>
    SoundFinished = 0,

    /// <summary>The platform started or stopped denying output (ADR 0025, ADR 0033): see <see cref="AudioEvent.Locked"/>.</summary>
    AudioLockChanged = 1,

    /// <summary>The output device or its layout changed.</summary>
    AudioDeviceChanged = 2,

    /// <summary>A playing Audio Stream ran out of decoded audio and went silent until the decoder caught up (ADR 0025's stream underrun): <see cref="AudioEvent.Voice"/> says which.</summary>
    StreamUnderrun = 3,
}

/// <summary>
/// Something the Audio Service tells the Game after a Frame's update (ADR 0025). Core has no ECS Events mechanism yet, so the service lists them in
/// <see cref="AudioService.Events"/> for the Frame instead.
/// </summary>
[UnstableApi]
public readonly struct AudioEvent
{
    internal AudioEvent(AudioEventKind kind, Voice voice, Entity entity, bool locked, int channels)
    {
        Kind = kind;
        Voice = voice;
        Entity = entity;
        Locked = locked;
        Channels = channels;
    }

    /// <summary>What happened.</summary>
    public AudioEventKind Kind { get; }

    /// <summary>For <see cref="AudioEventKind.SoundFinished"/> and <see cref="AudioEventKind.StreamUnderrun"/>: the Voice it is about.</summary>
    public Voice Voice { get; }

    /// <summary>For <see cref="AudioEventKind.SoundFinished"/> and <see cref="AudioEventKind.StreamUnderrun"/>: the Entity whose Audio Source owned the Voice, or the null Entity.</summary>
    public Entity Entity { get; }

    /// <summary>For <see cref="AudioEventKind.AudioLockChanged"/>: true when output is now denied, false when it is available again.</summary>
    public bool Locked { get; }

    /// <summary>For <see cref="AudioEventKind.AudioDeviceChanged"/>: the new channel count.</summary>
    public int Channels { get; }
}

/// <summary>
/// The Audio Service (ADR 0025): it does all the thinking on the Game thread and drives a thin <see cref="IAudioBackend"/>. Each Frame <see cref="Update(Game)"/>
/// reads the Audio Sources and the Audio Listener, computes every Voice's gains (distance attenuation, panning for mono, stereo, 5.1 and 7.1, optional Doppler, Bus
/// gains and ducking from the <see cref="Mixer"/>), culls and steals Voices by priority, and sends the Backend one blittable command batch. Answers come back through
/// the Backend's completion queue and turn into <see cref="Events"/>. In the final <c>Suspending</c> Frame the service pauses everything and resumes on the next Frame
/// (ADR 0033); while the platform denies output (the Audio Lock) its clock stands still, one-shots older than the limit are dropped and loops start on unlock.
/// Voices are cosmetic and never part of a Snapshot. The service belongs to the Game thread.
/// </summary>
[UnstableApi]
[Service]
public sealed class AudioService : IDisposable
{
    private const float ChangeEpsilon = 1e-4f;

    private enum SlotState : byte
    {
        Free,
        Held,
        Playing,
    }

    private struct Slot
    {
        public uint Generation;
        public SlotState State;
        public AudioClip? Clip;
        public int ClipId;
        public int Channels;
        public AudioStream? Stream;
        public StreamPlayer? Player;
        public int StreamId;
        public IContentRead? WholeRead;
        public bool FailureCounted;
        public int Bus;
        public float Gain;
        public float Pitch;
        public float Pan;
        public float MinDistance;
        public float MaxDistance;
        public float Rolloff;
        public bool Loop;
        public bool Spatial;
        public Vector3 Position;
        public Vector3 LastPosition;
        public bool HasLastPosition;
        public int Priority;
        public long Sequence;
        public ulong Entity;
        public long RequestedLayerTicks;
        public bool Sent;
        public AudioGains SentGains;
        public float SentPitch;
    }

    private sealed class Track
    {
        public int Slot;
        public uint Generation;
        public bool Live;
        public long Stamp;
    }

    private readonly IAudioBackend _backend;
    private readonly AudioOptions _options;
    private readonly int _channels;
    private readonly Slot[] _slots;
    private readonly Stack<int> _free = new();
    private readonly List<AudioCommand> _batch = [];
    private readonly List<AudioEvent> _events = [];
    private readonly Dictionary<AudioClip, (int Id, int Refs)> _clips = new(ReferenceEqualityComparer.Instance as IEqualityComparer<AudioClip>);
    private readonly List<int> _removedClips = [];
    private readonly List<int> _removedStreams = [];
    private readonly Dictionary<ulong, Track> _tracks = [];
    private readonly List<ulong> _stale = [];
    private Mixer _mixer;
    private float[] _busGain;
    private bool[] _busMuted;
    private bool[] _busActive;
    private float[] _busEffective;
    private int _nextClipId = 1;
    private int _nextStreamId = 1;
    private int _pumpStart;
    private int _streamDecodedFrames;
    private int _streamBufferedFrames;
    private long _streamUnderruns;
    private long _streamFailures;
    private long _sequence;
    private long _stamp;
    private bool _hasTime;
    private TimeSpan _lastTimestamp;
    private long _layerTicks;
    private long _clockTicks;
    private bool _locked;
    private bool _paused;
    private Vector3 _listenerPosition;
    private Vector3 _listenerForward = -Vector3.UnitZ;
    private Vector3 _listenerUp = Vector3.UnitY;
    private Vector3 _listenerVelocity;
    private float _listenerGain = 1f;
    private float _deltaSeconds;
    private bool _disposed;

    /// <summary>Creates a service that drives <paramref name="backend"/> and owns it: disposing the service disposes the Backend.</summary>
    /// <param name="backend">The Backend to drive.</param>
    /// <param name="options">Settings; the defaults when <see langword="null"/>.</param>
    public AudioService(IAudioBackend backend, AudioOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _options = options ?? new AudioOptions();
        ArgumentOutOfRangeException.ThrowIfLessThan(_options.MaxVoices, 1);
        _channels = AudioFormat.ChannelCount(backend.Layout);
        _slots = new Slot[_options.MaxVoices];
        for (var i = _slots.Length - 1; i >= 0; i--)
        {
            _free.Push(i);
        }

        _mixer = _options.Mixer ?? Mixer.Default;
        _busGain = new float[_mixer.Buses.Count];
        _busMuted = new bool[_mixer.Buses.Count];
        _busActive = new bool[_mixer.Buses.Count];
        _busEffective = new float[_mixer.Buses.Count];
        ResetBuses();
    }

    /// <summary>The Asset Service the Audio Sources' clips are looked up in. <see cref="Update(Game)"/> sets it from the Game when it has one.</summary>
    public AssetService? Assets { get; set; }

    /// <summary>
    /// Set while a Prediction Set is being re-run (<c>SystemContext.IsReRun</c>): <see cref="Play"/> plays nothing then, because the sound was already started
    /// the first time that tick ran.
    /// </summary>
    public bool IsReRun { get; set; }

    /// <summary>The Mixer whose Buses sounds play into.</summary>
    public Mixer Mixer => _mixer;

    /// <summary>True while the platform denies output (the Audio Lock).</summary>
    public bool IsLocked => _locked;

    /// <summary>True from the final <c>Suspending</c> Frame until the next Frame.</summary>
    public bool IsPaused => _paused;

    /// <summary>The number of Voices that are playing or held for the unlock.</summary>
    public int VoiceCount => _slots.Length - _free.Count;

    /// <summary>The service's clock: the layer clock without the time spent locked or suspended. It is what Voice starts are scheduled on.</summary>
    public TimeSpan Clock => TimeSpan.FromTicks(_clockTicks);

    /// <summary>The frames the playing Audio Streams decoded in the last <see cref="Update(TimeSpan, LifecycleState, World?)"/>: never more than <see cref="AudioOptions.StreamDecodeFramesPerFrame"/> plus one unit.</summary>
    public int StreamDecodedFrames => _streamDecodedFrames;

    /// <summary>The decoded frames the playing Audio Streams hold ahead of their speakers, which is what <see cref="NotifyMemoryWarning"/> gives back.</summary>
    public int StreamBufferedFrames => _streamBufferedFrames;

    /// <summary>How many times a playing Audio Stream ran dry (<see cref="AudioEventKind.StreamUnderrun"/>) since the service began.</summary>
    public long StreamUnderruns => _streamUnderruns;

    /// <summary>How many Audio Streams stopped decoding because their file was damaged or could not be read since the service began.</summary>
    public long StreamFailures => _streamFailures;

    /// <summary>What happened since the last <see cref="Update(TimeSpan, LifecycleState, World?)"/> began; the list is replaced at the next one.</summary>
    public IReadOnlyList<AudioEvent> Events => _events;

    /// <summary>Replaces the Mixer. Bus gains and mutes return to the new Mixer's defaults, and each Voice keeps its Bus by name, falling back to the master.</summary>
    public void SetMixer(Mixer mixer)
    {
        ArgumentNullException.ThrowIfNull(mixer);
        var names = new string?[_slots.Length];
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].State != SlotState.Free)
            {
                names[i] = _mixer.Buses[_slots[i].Bus].Name;
            }
        }

        _mixer = mixer;
        _busGain = new float[mixer.Buses.Count];
        _busMuted = new bool[mixer.Buses.Count];
        _busActive = new bool[mixer.Buses.Count];
        _busEffective = new float[mixer.Buses.Count];
        ResetBuses();
        for (var i = 0; i < _slots.Length; i++)
        {
            if (names[i] is { } name)
            {
                _slots[i].Bus = Math.Max(mixer.IndexOf(name), 0);
            }
        }
    }

    /// <summary>Sets the linear gain of a Bus, which every Voice on it and on its child Buses follows.</summary>
    /// <exception cref="ArgumentException">There is no Bus of that name.</exception>
    public void SetBusGain(string bus, float gain)
    {
        if (!(gain >= 0f) || float.IsInfinity(gain))
        {
            throw new ArgumentOutOfRangeException(nameof(gain), gain, "A Bus gain is a finite number, zero or more.");
        }

        _busGain[BusIndex(bus)] = gain;
    }

    /// <summary>The current linear gain of a Bus.</summary>
    /// <exception cref="ArgumentException">There is no Bus of that name.</exception>
    public float GetBusGain(string bus) => _busGain[BusIndex(bus)];

    /// <summary>Mutes or unmutes a Bus.</summary>
    /// <exception cref="ArgumentException">There is no Bus of that name.</exception>
    public void SetBusMuted(string bus, bool muted) => _busMuted[BusIndex(bus)] = muted;

    /// <summary>Places the listener by hand. An Audio Listener Component in the World overrides this at each Update.</summary>
    public void SetListener(Vector3 position, Vector3 forward, Vector3 up, Vector3 velocity = default, float gain = 1f)
    {
        _listenerPosition = position;
        _listenerForward = forward;
        _listenerUp = up;
        _listenerVelocity = velocity;
        _listenerGain = gain;
    }

    /// <summary>
    /// Plays <paramref name="clip"/>. The Voice starts at the next <see cref="Update(Game)"/>. Returns <see cref="Voice.None"/> and plays nothing while
    /// <see cref="IsReRun"/> is set, or when the service is full of Voices that outrank the new one.
    /// </summary>
    /// <exception cref="ArgumentException">The Bus does not exist in the Mixer.</exception>
    /// <exception cref="InvalidOperationException">The clip has been released by the Asset Service.</exception>
    public Voice Play(AudioClip clip, in PlayParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(clip);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (clip.IsReleased)
        {
            throw new InvalidOperationException("The clip has been released by the Asset Service.");
        }

        var bus = parameters.Bus is null ? 0 : BusIndex(parameters.Bus);
        if (IsReRun)
        {
            return Voice.None;
        }

        return Start(clip, bus, in parameters, 0);
    }

    /// <summary>Plays <paramref name="clip"/> with <see cref="PlayParameters.Default"/>.</summary>
    public Voice Play(AudioClip clip) => Play(clip, PlayParameters.Default);

    /// <summary>
    /// Plays <paramref name="stream"/>: the Voice reads and decodes the file a little ahead of itself (ADR 0025) and starts once about a quarter of the lookahead is ready,
    /// which takes a few Frames. Everything else is as for <see cref="Play(AudioClip, in PlayParameters)"/>. On a Backend that cannot stream the whole file is read and
    /// decoded into a clip before the Voice starts.
    /// </summary>
    /// <exception cref="ArgumentException">The Bus does not exist in the Mixer.</exception>
    /// <exception cref="InvalidOperationException">The stream has been released by the Asset Service.</exception>
    public Voice Play(AudioStream stream, in PlayParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (stream.IsReleased)
        {
            throw new InvalidOperationException("The stream has been released by the Asset Service.");
        }

        var bus = parameters.Bus is null ? 0 : BusIndex(parameters.Bus);
        if (IsReRun)
        {
            return Voice.None;
        }

        return Start(stream, bus, in parameters, 0);
    }

    /// <summary>Plays <paramref name="stream"/> with <see cref="PlayParameters.Default"/>.</summary>
    public Voice Play(AudioStream stream) => Play(stream, PlayParameters.Default);

    /// <summary>
    /// Tells the service the platform is short of memory (ADR 0025): every playing Audio Stream gives back the audio it has decoded ahead of its speakers and the memory its
    /// decoder works in, and decodes them again from a checkpoint as playback needs them, so the sound carries on from where it was after a short silence. Clips are not touched;
    /// the Asset Service decides what to release. Returns how many decoded frames were given back.
    /// </summary>
    public int NotifyMemoryWarning()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var released = 0;
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Player is { } player)
            {
                released += player.Release(_slots[i].Sent);
            }
        }

        return released;
    }

    /// <summary>Stops a Voice. A stale or <see cref="Voice.None"/> handle is ignored. A stopped Voice raises no <see cref="AudioEventKind.SoundFinished"/>.</summary>
    public void Stop(Voice voice)
    {
        if (TryFind(voice, out var index))
        {
            Free(index, true);
        }
    }

    /// <summary>Whether the Voice is still playing (or held for the unlock).</summary>
    public bool IsPlaying(Voice voice) => TryFind(voice, out _);

    /// <summary>Changes a Voice's gain.</summary>
    public void SetGain(Voice voice, float gain)
    {
        if (TryFind(voice, out var index))
        {
            _slots[index].Gain = Math.Max(gain, 0f);
        }
    }

    /// <summary>Changes a Voice's playback rate.</summary>
    public void SetPitch(Voice voice, float pitch)
    {
        if (TryFind(voice, out var index) && pitch > 0f)
        {
            _slots[index].Pitch = pitch;
        }
    }

    /// <summary>Moves a spatial Voice.</summary>
    public void SetPosition(Voice voice, Vector3 position)
    {
        if (TryFind(voice, out var index))
        {
            _slots[index].Position = position;
        }
    }

    /// <summary>Runs one Frame of the service from <paramref name="game"/>: its Frame Request, its first World's Audio Sources and its Asset Service.</summary>
    public void Update(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        Assets ??= game.Assets;
        var request = game.Services.Get<PlatformService>().Request;
        Update(request.Timestamp, request.Lifecycle, game.World);
    }

    /// <summary>
    /// Runs one Frame of the service: reads the Backend's completions, applies the lifecycle (pause-all in the final <see cref="LifecycleState.Suspending"/> Frame,
    /// resume on the next Frame), reconciles the Audio Sources of <paramref name="world"/>, resolves every Voice and sends the Backend one command batch.
    /// </summary>
    /// <param name="timestamp">The Frame's layer-clock timestamp.</param>
    /// <param name="lifecycle">The Frame's lifecycle state.</param>
    /// <param name="world">The World whose Audio Sources and Audio Listener to read, or <see langword="null"/> for none.</param>
    public void Update(TimeSpan timestamp, LifecycleState lifecycle, World? world)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _events.Clear();

        var delta = _hasTime ? Math.Max((timestamp - _lastTimestamp).Ticks, 0) : 0;
        _hasTime = true;
        _lastTimestamp = timestamp;
        var resuming = _paused && lifecycle != LifecycleState.Suspending;
        if (resuming)
        {
            // The layer withheld Frames while suspended; that gap is not audio time.
            delta = 0;
        }

        _layerTicks += delta;
        var wasLocked = _locked;
        DrainCompletions();

        if (resuming)
        {
            _paused = false;
            _batch.Add(new AudioCommand { Kind = AudioCommandKind.ResumeAll, Ticks = _clockTicks });
        }

        // A Frame that saw the lock begin or end spans time that was at least partly denied, so it is not counted either.
        if (!wasLocked && !_locked)
        {
            _clockTicks += delta;
        }

        _deltaSeconds = (float)(delta / (double)TimeSpan.TicksPerSecond);
        if (world is not null)
        {
            Reconcile(world);
        }

        PumpStreams();
        Resolve();

        if (lifecycle == LifecycleState.Suspending && !_paused)
        {
            _paused = true;
            _batch.Add(new AudioCommand { Kind = AudioCommandKind.PauseAll, Ticks = _clockTicks });
        }

        // Stops queued by Stop or by stealing between Frames are in the batch already, ahead of this Frame's own commands.
        _backend.Submit(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_batch), _clockTicks);
        _batch.Clear();
        foreach (var id in _removedClips)
        {
            _backend.RemoveClip(id);
        }

        _removedClips.Clear();
        foreach (var id in _removedStreams)
        {
            _backend.RemoveStream(id);
        }

        _removedStreams.Clear();
    }

    /// <summary>Stops every Voice and disposes the Backend.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _backend.Dispose();
    }

    private int BusIndex(string bus)
    {
        ArgumentNullException.ThrowIfNull(bus);
        var index = _mixer.IndexOf(bus);
        return index >= 0 ? index : throw new ArgumentException($"The Mixer has no Bus called '{bus}'.", nameof(bus));
    }

    private void ResetBuses()
    {
        for (var i = 0; i < _mixer.Buses.Count; i++)
        {
            _busGain[i] = _mixer.Buses[i].Gain;
            _busMuted[i] = _mixer.Buses[i].Muted;
        }
    }

    private bool TryFind(Voice voice, out int index)
    {
        index = (int)(uint)voice.Value - 1;
        return voice.Value != 0
            && (uint)index < (uint)_slots.Length
            && _slots[index].State != SlotState.Free
            && _slots[index].Generation == (uint)(voice.Value >> 32);
    }

    private Voice HandleOf(int index) => new(((ulong)_slots[index].Generation << 32) | (uint)(index + 1));

    private Voice Start(AudioClip clip, int bus, in PlayParameters p, ulong entity)
    {
        var index = Allocate(p.Priority);
        if (index < 0)
        {
            return Voice.None;
        }

        ref var slot = ref _slots[index];
        Fill(ref slot, bus, in p, entity);
        slot.Clip = clip;
        slot.ClipId = Acquire(clip);
        slot.Channels = clip.Channels;
        return HandleOf(index);
    }

    private Voice Start(AudioStream stream, int bus, in PlayParameters p, ulong entity)
    {
        var id = _nextStreamId++;
        StreamPlayer? player;
        try
        {
            var lookahead = (int)Math.Ceiling(stream.SampleRate * Math.Clamp(_options.StreamLookaheadSeconds, 0.05, 30.0));
            player = StreamPlayer.Open(stream, p.Loop, _options.StreamReadChunkBytes, lookahead, capacity => _backend.AddStream(id, stream.Channels, stream.SampleRate, capacity));
        }
        catch (AudioDecodeException)
        {
            _streamFailures++;
            return Voice.None;
        }

        var index = Allocate(p.Priority);
        if (index < 0)
        {
            if (player is not null)
            {
                _backend.RemoveStream(id);
            }

            return Voice.None;
        }

        ref var slot = ref _slots[index];
        Fill(ref slot, bus, in p, entity);
        slot.Stream = stream;
        slot.Channels = stream.Channels;
        slot.Player = player;
        slot.StreamId = id;
        if (player is null)
        {
            // The Backend cannot stream: read the whole file, decode it to a clip and play that.
            slot.WholeRead = stream.Area.Read(stream.Pack, stream.FileOffset, stream.FileLength);
        }

        return HandleOf(index);
    }

    private void Fill(ref Slot slot, int bus, in PlayParameters p, ulong entity)
    {
        slot.State = _locked ? SlotState.Held : SlotState.Playing;
        slot.Bus = bus;
        slot.Gain = Math.Max(p.Gain, 0f);
        slot.Pitch = p.Pitch > 0f ? p.Pitch : 1f;
        slot.Pan = p.Pan;
        slot.MinDistance = p.MinDistance;
        slot.MaxDistance = p.MaxDistance;
        slot.Rolloff = p.Rolloff;
        slot.Loop = p.Loop;
        slot.Spatial = p.Spatial;
        slot.Position = p.Position;
        slot.LastPosition = p.Position;
        slot.HasLastPosition = false;
        slot.Priority = p.Priority;
        slot.Sequence = ++_sequence;
        slot.Entity = entity;
        slot.RequestedLayerTicks = _layerTicks;
        slot.Sent = false;
    }

    private int Allocate(int priority)
    {
        if (_free.Count > 0)
        {
            return _free.Pop();
        }

        // Full: steal the lowest priority, oldest first, unless the newcomer is lower than all of them.
        var victim = -1;
        for (var i = 0; i < _slots.Length; i++)
        {
            if (victim < 0
                || _slots[i].Priority < _slots[victim].Priority
                || (_slots[i].Priority == _slots[victim].Priority && _slots[i].Sequence < _slots[victim].Sequence))
            {
                victim = i;
            }
        }

        if (_slots[victim].Priority > priority)
        {
            return -1;
        }

        Free(victim, true);
        return _free.Pop();
    }

    private void Free(int index, bool stopInBackend)
    {
        ref var slot = ref _slots[index];
        if (stopInBackend && slot.Sent)
        {
            _batch.Add(new AudioCommand { Kind = AudioCommandKind.StopVoice, Voice = HandleOf(index).Value, Ticks = _clockTicks });
        }

        if (slot.Clip is not null)
        {
            Release(slot.Clip);
        }

        if (slot.Player is not null)
        {
            _removedStreams.Add(slot.StreamId);
        }

        if (slot.Entity != 0 && _tracks.TryGetValue(slot.Entity, out var track) && track.Slot == index)
        {
            track.Live = false;
        }

        var generation = slot.Generation + 1;
        slot = default;
        slot.Generation = generation == 0 ? 1 : generation;
        _free.Push(index);
    }

    private int Acquire(AudioClip clip)
    {
        if (_clips.TryGetValue(clip, out var entry))
        {
            _clips[clip] = (entry.Id, entry.Refs + 1);
            return entry.Id;
        }

        var id = _nextClipId++;
        _clips[clip] = (id, 1);
        _backend.AddClip(id, clip);
        return id;
    }

    private void Release(AudioClip clip)
    {
        var entry = _clips[clip];
        if (entry.Refs > 1)
        {
            _clips[clip] = (entry.Id, entry.Refs - 1);
            return;
        }

        _clips.Remove(clip);
        _removedClips.Add(entry.Id);
    }

    private void DrainCompletions()
    {
        while (_backend.Completions.TryDequeue(out var completion))
        {
            switch (completion.Kind)
            {
                case AudioCompletionKind.VoiceFinished:
                    var voice = new Voice(completion.Voice);
                    if (TryFind(voice, out var index))
                    {
                        _events.Add(new AudioEvent(AudioEventKind.SoundFinished, voice, new Entity(_slots[index].Entity), false, 0));
                        Free(index, false);
                    }

                    break;
                case AudioCompletionKind.StreamUnderrun:
                    var starved = new Voice(completion.Voice);
                    if (TryFind(starved, out var starvedIndex))
                    {
                        _streamUnderruns++;
                        _events.Add(new AudioEvent(AudioEventKind.StreamUnderrun, starved, new Entity(_slots[starvedIndex].Entity), false, 0));
                    }

                    break;
                case AudioCompletionKind.LockChanged:
                    var locked = completion.Value != 0;
                    if (locked != _locked)
                    {
                        _locked = locked;
                        _events.Add(new AudioEvent(AudioEventKind.AudioLockChanged, Voice.None, default, locked, 0));
                        if (!locked)
                        {
                            ReleaseHeld();
                        }
                    }

                    break;
                case AudioCompletionKind.DeviceChanged:
                    _events.Add(new AudioEvent(AudioEventKind.AudioDeviceChanged, Voice.None, default, false, completion.Value));
                    break;
            }
        }
    }

    // The lock lifted: loops start, one-shots start unless they waited longer than the limit.
    private void ReleaseHeld()
    {
        var limit = _options.LockedOneShotMaxAge.Ticks;
        for (var i = 0; i < _slots.Length; i++)
        {
            ref var slot = ref _slots[i];
            if (slot.State != SlotState.Held)
            {
                continue;
            }

            if (slot.Loop || _layerTicks - slot.RequestedLayerTicks <= limit)
            {
                slot.State = SlotState.Playing;
            }
            else
            {
                Free(i, false);
            }
        }
    }

    private void Reconcile(World world)
    {
        _stamp++;
        var haveListener = false;
        for (var a = 0; a < world.ArchetypeCount; a++)
        {
            var archetype = world.GetArchetype(a);
            var hasSource = archetype.Has(AudioSource.Descriptor);
            var hasListener = !haveListener && archetype.Has(AudioListener.Descriptor);
            if (!hasSource && !hasListener)
            {
                continue;
            }

            for (var c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.GetChunk(c);
                if (hasListener && chunk.Count > 0)
                {
                    var listener = chunk.GetColumn<AudioListener>()[0];
                    SetListener(listener.Position, listener.Forward, listener.Up, listener.Velocity, listener.Gain);
                    haveListener = true;
                }

                if (hasSource)
                {
                    var sources = chunk.GetColumn<AudioSource>();
                    var entities = chunk.Entities;
                    for (var r = 0; r < sources.Length; r++)
                    {
                        Reconcile(entities[r], in sources[r]);
                    }
                }
            }
        }

        _stale.Clear();
        foreach (var (entity, track) in _tracks)
        {
            if (track.Stamp != _stamp)
            {
                _stale.Add(entity);
            }
        }

        foreach (var entity in _stale)
        {
            Untrack(entity);
        }
    }

    private void Reconcile(Entity entity, in AudioSource source)
    {
        var playing = (source.Flags & AudioSourceFlags.Playing) != 0;
        if (!_tracks.TryGetValue(entity.Value, out var track))
        {
            if (!playing || IsReRun || Assets is null)
            {
                return;
            }

            // A source with a stream plays the stream; the clip is for sources without one.
            AudioClip? clip = null;
            AudioStream? stream = null;
            if (!source.Stream.IsNull)
            {
                if (!Assets.TryGet(source.Stream, out stream) || stream is null || stream.IsReleased)
                {
                    return;
                }
            }
            else if (!Assets.TryGet(source.Clip, out clip) || clip is null || clip.IsReleased)
            {
                return;
            }

            var parameters = new PlayParameters
            {
                Gain = source.Gain,
                Pitch = source.Pitch,
                Pan = source.Pan,
                Loop = (source.Flags & AudioSourceFlags.Loop) != 0,
                Spatial = (source.Flags & AudioSourceFlags.Spatial) != 0,
                Position = source.Position,
                MinDistance = source.MinDistance,
                MaxDistance = source.MaxDistance,
                Rolloff = source.Rolloff,
                Priority = source.Priority,
            };
            var sourceBus = Math.Clamp(source.Bus, 0, _mixer.Buses.Count - 1);
            var voice = stream is not null ? Start(stream, sourceBus, in parameters, entity.Value) : Start(clip!, sourceBus, in parameters, entity.Value);
            if (voice.IsNone)
            {
                return;
            }

            _tracks[entity.Value] = new Track { Slot = (int)(uint)voice.Value - 1, Generation = (uint)(voice.Value >> 32), Live = true, Stamp = _stamp };
            return;
        }

        track.Stamp = _stamp;
        if (!playing)
        {
            Untrack(entity.Value);
            return;
        }

        if (track.Live && _slots[track.Slot].Generation == track.Generation && _slots[track.Slot].State != SlotState.Free)
        {
            ref var slot = ref _slots[track.Slot];
            slot.Gain = Math.Max(source.Gain, 0f);
            slot.Pitch = source.Pitch > 0f ? source.Pitch : 1f;
            slot.Pan = source.Pan;
            slot.Position = source.Position;
            slot.MinDistance = source.MinDistance;
            slot.MaxDistance = source.MaxDistance;
            slot.Rolloff = source.Rolloff;
            slot.Bus = Math.Clamp(source.Bus, 0, _mixer.Buses.Count - 1);
        }
    }

    private void Untrack(ulong entity)
    {
        if (!_tracks.Remove(entity, out var track))
        {
            return;
        }

        if (track.Live && _slots[track.Slot].Generation == track.Generation && _slots[track.Slot].State != SlotState.Free)
        {
            Free(track.Slot, true);
        }
    }

    // Gives the streaming Voices the Frame's decoding budget in turn, starting from a different Voice each Frame so that none is always last, and finishes
    // the whole-file reads of Voices on a Backend that cannot stream.
    private void PumpStreams()
    {
        var budget = Math.Max(_options.StreamDecodeFramesPerFrame, 1);
        var decoded = 0;
        var buffered = 0;
        var count = _slots.Length;
        _pumpStart = (_pumpStart + 1) % count;
        for (var k = 0; k < count; k++)
        {
            var i = (_pumpStart + k) % count;
            if (_slots[i].State == SlotState.Free || _slots[i].Stream is null)
            {
                continue;
            }

            if (_slots[i].WholeRead is not null)
            {
                LoadWhole(i);
                continue;
            }

            if (_slots[i].Player is not { } player)
            {
                continue;
            }

            player.Pump(ref budget);
            decoded += player.Decoded;
            player.Decoded = 0;
            buffered += player.BufferedFrames;
            if (player.Failed && !_slots[i].FailureCounted)
            {
                _slots[i].FailureCounted = true;
                _streamFailures++;
            }
        }

        _streamDecodedFrames = decoded;
        _streamBufferedFrames = buffered;
    }

    // The fallback for a Backend without streams: when the whole file has been read, decode it to a clip and let the Voice play that. A file that cannot be read or
    // decoded ends the Voice with a SoundFinished event, as a stream that fails part-way does.
    private void LoadWhole(int index)
    {
        var read = _slots[index].WholeRead!;
        var status = read.Poll();
        if (status == ContentReadStatus.Pending)
        {
            return;
        }

        AudioClip? clip = null;
        if (status == ContentReadStatus.Complete)
        {
            try
            {
                clip = AudioClipFormat.Decode(read.Data);
            }
            catch (AudioDecodeException)
            {
            }
        }

        if (clip is null)
        {
            _streamFailures++;
            _events.Add(new AudioEvent(AudioEventKind.SoundFinished, HandleOf(index), new Entity(_slots[index].Entity), false, 0));
            Free(index, false);
            return;
        }

        _slots[index].WholeRead = null;
        _slots[index].Clip = clip;
        _slots[index].ClipId = Acquire(clip);
    }

    // Works out every Bus's effective gain, then each Voice's per-channel gains and rate, and queues the start and update commands.
    private void Resolve()
    {
        Array.Clear(_busActive);
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].State != SlotState.Playing)
            {
                continue;
            }

            for (var bus = _slots[i].Bus; bus >= 0; bus = _mixer.Buses[bus].Parent)
            {
                _busActive[bus] = true;
            }
        }

        for (var i = 0; i < _mixer.Buses.Count; i++)
        {
            var bus = _mixer.Buses[i];
            var gain = _busMuted[i] ? 0f : _busGain[i];
            if (bus.DuckedBy >= 0 && _busActive[bus.DuckedBy])
            {
                gain *= bus.DuckGain;
            }

            _busEffective[i] = gain * (bus.Parent >= 0 ? _busEffective[bus.Parent] : 1f);
        }

        var layout = _backend.Layout;
        for (var i = 0; i < _slots.Length; i++)
        {
            ref var slot = ref _slots[i];
            if (slot.State != SlotState.Playing)
            {
                continue;
            }

            // A stream Voice starts once it has decoded enough to play without running dry at once; a fallback stream once its clip is decoded.
            if (slot.Player is { } player ? !slot.Sent && !player.Ready : slot.Clip is null)
            {
                continue;
            }

            var gain = slot.Gain * _busEffective[slot.Bus] * _listenerGain;
            var pitch = slot.Pitch;
            AudioGains gains;
            if (slot.Spatial)
            {
                var distance = Vector3.Distance(slot.Position, _listenerPosition);
                gain *= Spatializer.Attenuation(distance, slot.MinDistance, slot.MaxDistance, slot.Rolloff);
                gains = slot.Channels == 1
                    ? Spatializer.Pan(layout, Spatializer.AzimuthOf(slot.Position, _listenerPosition, _listenerForward, _listenerUp), gain)
                    : Spatializer.Balance(layout, 0f, gain);
                if (_options.DopplerFactor > 0f && slot.HasLastPosition && _deltaSeconds > 0f && distance > 1e-4f)
                {
                    pitch *= Doppler(slot.Position, (slot.Position - slot.LastPosition) / _deltaSeconds, distance);
                }
            }
            else
            {
                gains = slot.Channels == 1
                    ? Spatializer.Pan(layout, slot.Pan * (MathF.PI / 2f), gain)
                    : Spatializer.Balance(layout, slot.Pan, gain);
            }

            slot.LastPosition = slot.Position;
            slot.HasLastPosition = true;

            var handle = HandleOf(i).Value;
            if (!slot.Sent)
            {
                _batch.Add(new AudioCommand
                {
                    Kind = AudioCommandKind.StartVoice,
                    Flags = slot.Player is not null ? AudioCommandFlags.Stream : slot.Loop ? AudioCommandFlags.Loop : AudioCommandFlags.None,
                    Voice = handle,
                    Clip = slot.Player is not null ? slot.StreamId : slot.ClipId,
                    Ticks = _clockTicks,
                    Pitch = pitch,
                    Gains = gains,
                });
                slot.Sent = true;
                slot.SentGains = gains;
                slot.SentPitch = pitch;
            }
            else if (Changed(in gains, in slot.SentGains) || Math.Abs(pitch - slot.SentPitch) > ChangeEpsilon)
            {
                _batch.Add(new AudioCommand { Kind = AudioCommandKind.UpdateVoice, Voice = handle, Ticks = _clockTicks, Pitch = pitch, Gains = gains });
                slot.SentGains = gains;
                slot.SentPitch = pitch;
            }
        }
    }

    private float Doppler(Vector3 source, Vector3 sourceVelocity, float distance)
    {
        // u points from the source to the listener; a source moving along u or a listener moving against it raises the pitch.
        var u = (_listenerPosition - source) / distance;
        var c = AudioFormat.SpeedOfSound;
        var listener = Math.Min(Vector3.Dot(u, _listenerVelocity) * _options.DopplerFactor, c * 0.9f);
        var emitter = Math.Min(Vector3.Dot(u, sourceVelocity) * _options.DopplerFactor, c * 0.9f);
        return (c - listener) / (c - emitter);
    }

    private bool Changed(in AudioGains a, in AudioGains b)
    {
        for (var c = 0; c < _channels; c++)
        {
            if (Math.Abs(a[c] - b[c]) > ChangeEpsilon)
            {
                return true;
            }
        }

        return false;
    }
}
