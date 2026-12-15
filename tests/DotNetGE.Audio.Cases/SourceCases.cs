using System;
using System.Linq;
using System.Numerics;
using DotNetGE.Assets;
using DotNetGE.Content.Build;
using DotNetGE.Ecs;
using DotNetGE.Hosting;
using DotNetGE.Platform.Headless;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Audio.Cases;

/// <summary>Audio Sources and the Audio Listener in a World, with clips and Mixers that were baked, mounted and loaded by the Asset Service (ADR 0025).</summary>
public static class SourceCases
{
    private static readonly double Tolerance = Tolerances.Of("mix-sample");

    private sealed class ClipImporter : IAssetImporter
    {
        public string Kind => AudioClipFormat.Kind;

        public int Version => 1;

        public byte[] Import(ImportContext context) => AudioClipFormat.FromWav(context.Source);
    }

    private sealed class MixerImporter : IAssetImporter
    {
        public string Kind => MixerFormat.Kind;

        public int Version => 1;

        public byte[] Import(ImportContext context) => context.Source;
    }

    private sealed class Content
    {
        public Content()
        {
            var request = new BakeRequest { TargetProfile = "win-x64", EngineVersion = "0.1.0" };
            request.Importers.Add(new ClipImporter());
            request.Importers.Add(new MixerImporter());
            request.Sources.Add(new ContentSource("sfx/beep.wav", Sound.Wav(1, 1, 48000, 16, Sound.Pcm16(Sound.Constant(100, 16384))), AudioClipFormat.Kind));
            request.Sources.Add(new ContentSource("sfx/hum.wav", Sound.Wav(1, 1, 48000, 16, Sound.Pcm16(Sound.Constant(4800, 16384))), AudioClipFormat.Kind));
            request.Sources.Add(new ContentSource(
                "mix/main.mixer",
                MixerFormat.Encode(new Mixer([new MixerBus("Master"), new MixerBus("Sfx", parent: 0, gain: 0.5f)])),
                MixerFormat.Kind));
            var baked = ContentBaker.Bake(request);
            var area = new MemoryContentArea();
            foreach (var file in baked.Files)
            {
                area.Add(file.Key, file.Value);
            }

            Assets = new AssetService(area);
            Assets.RegisterLoader(new AudioClipLoader());
            Assets.RegisterLoader(new MixerLoader());
            Assets.Mount();
            Settle();
        }

        public AssetService Assets { get; }

        public AssetRef<AudioClip> Beep { get; } = new(AssetId.FromPath("sfx/beep.wav"));

        public AssetRef<AudioClip> Hum { get; } = new(AssetId.FromPath("sfx/hum.wav"));

        public AssetRef<Mixer> Main { get; } = new(AssetId.FromPath("mix/main.mixer"));

        public void Settle()
        {
            for (var pumps = 0; pumps < 200; pumps++)
            {
                Assets.Pump();
                if (Assets.LoadingCount == 0 && Assets.IsMountSettled)
                {
                    return;
                }
            }

            throw new InvalidOperationException("the Asset Service never finished loading");
        }

        public AudioClip Clip(AssetRef<AudioClip> reference)
        {
            Assets.TryGet(reference, out var clip);
            return clip ?? throw new InvalidOperationException("the clip is not loaded");
        }
    }

    [Case]
    public static void A_baked_clip_loads_through_the_Asset_Service_and_plays_as_the_samples_that_were_baked()
    {
        var content = new Content();
        content.Assets.Load(content.Beep);
        content.Settle();
        var clip = content.Clip(content.Beep);

        Assert.Equal(1, clip.Channels);
        Assert.Equal(48000, clip.SampleRate);
        Assert.Equal(100, clip.FrameCount);
        Assert.False(clip.IsReleased);

        using var rig = new Rig(AudioLayout.Mono);
        rig.Service.Play(clip);
        rig.Frame(0);
        var mix = rig.Backend.Render(100);
        Assert.Near(0.5, mix[0], Tolerance);
        Assert.Near(0.5, mix[99], Tolerance);
    }

    [Case]
    public static void A_baked_Mixer_loads_and_replaces_the_service_Mixer()
    {
        var content = new Content();
        content.Assets.Load(content.Main);
        content.Settle();
        Assert.True(content.Assets.TryGet(content.Main, out var mixer));

        using var rig = new Rig(AudioLayout.Mono);
        rig.Service.SetMixer(mixer!);
        var parameters = PlayParameters.Default;
        parameters.Bus = "Sfx";
        parameters.Loop = true;
        rig.Service.Play(Sound.Mono(Sound.Constant(1000, 16384)), parameters);
        rig.Frame(0);

        Assert.Equal(2, rig.Service.Mixer.Buses.Count);
        Assert.Near(0.25, rig.Backend.Render(1)[0], Tolerance);
    }

    [Case]
    public static void An_Audio_Source_starts_its_Voice_once_the_clip_is_Ready_and_finishes_with_an_event_for_its_Entity()
    {
        var content = new Content();
        using var world = new World();
        using var rig = new Rig(AudioLayout.Mono);
        rig.Service.Assets = content.Assets;
        var entity = world.Create();
        world.Add(entity, AudioSource.Create(content.Beep));

        rig.Frame(0, world: world);
        Assert.Equal(0, rig.Service.VoiceCount);

        content.Assets.Load(content.Beep);
        content.Settle();
        rig.Frame(16, world: world);
        Assert.Equal(1, rig.Service.VoiceCount);
        // The Voice starts at the service clock, 16 ms in: frame 768.
        var mix = rig.Backend.Render(768 + 200);
        Assert.Equal(0f, mix[767]);
        Assert.Near(0.5, mix[768], Tolerance);
        Assert.Near(0.5, mix[768 + 99], Tolerance);
        Assert.Equal(0f, mix[768 + 100]);

        rig.Frame(32, world: world);
        Assert.Equal(1, rig.Service.Events.Count);
        Assert.Equal(AudioEventKind.SoundFinished, rig.Service.Events[0].Kind);
        Assert.Equal(entity, rig.Service.Events[0].Entity);
        Assert.Equal(0, rig.Service.VoiceCount);

        // A finished one-shot stays finished until the source is switched off and on again.
        rig.Frame(48, world: world);
        Assert.Equal(0, rig.Service.VoiceCount);
        world.Get<AudioSource>(entity).Flags = AudioSourceFlags.None;
        rig.Frame(64, world: world);
        world.Get<AudioSource>(entity).Flags = AudioSourceFlags.Playing;
        rig.Frame(80, world: world);
        Assert.Equal(1, rig.Service.VoiceCount);
    }

    [Case]
    public static void Changing_an_Audio_Source_updates_its_Voice_and_clearing_or_destroying_it_stops_the_Voice()
    {
        var content = new Content();
        content.Assets.Load(content.Hum);
        content.Settle();
        using var world = new World();
        var backend = new RecordingBackend(AudioLayout.Mono);
        using var service = new AudioService(backend) { Assets = content.Assets };
        var first = world.Create();
        var second = world.Create();
        var source = AudioSource.Create(content.Hum);
        source.Flags = AudioSourceFlags.Playing | AudioSourceFlags.Loop;
        world.Add(first, source);
        world.Add(second, source);

        service.Update(TimeSpan.Zero, LifecycleState.Active, world);
        Assert.Equal(2, service.VoiceCount);

        world.Get<AudioSource>(first).Gain = 0.5f;
        service.Update(TimeSpan.FromMilliseconds(16), LifecycleState.Active, world);
        var update = backend.Batches[1].Commands.Single();
        Assert.Equal(AudioCommandKind.UpdateVoice, update.Kind);
        Assert.Near(0.5, update.Gains[0], Tolerance);

        world.Get<AudioSource>(first).Flags = AudioSourceFlags.None;
        world.Destroy(second);
        service.Update(TimeSpan.FromMilliseconds(32), LifecycleState.Active, world);

        Assert.Equal(0, service.VoiceCount);
        Assert.Equal(2, backend.Batches[2].Commands.Count(c => c.Kind == AudioCommandKind.StopVoice));
        Assert.Equal(0, backend.Inner.VoiceCount);
    }

    [Case]
    public static void The_Audio_Listener_in_the_World_places_the_ears_and_a_spatial_Audio_Source_follows_it()
    {
        var content = new Content();
        content.Assets.Load(content.Hum);
        content.Settle();
        using var world = new World();
        using var rig = new Rig();
        rig.Service.Assets = content.Assets;

        var listener = world.Create();
        var ears = AudioListener.Create();
        ears.Forward = Vector3.UnitX;
        world.Add(listener, ears);

        var emitter = world.Create();
        var source = AudioSource.Create(content.Hum);
        source.Flags = AudioSourceFlags.Playing | AudioSourceFlags.Loop | AudioSourceFlags.Spatial;
        source.Position = new Vector3(0, 0, -10);
        world.Add(emitter, source);

        rig.Frame(0, world: world);
        var mix = rig.Backend.Render(300);

        // Facing +X with +Y up, -Z is hard left at distance 10: a tenth of the clip's 0.5.
        Assert.Near(0.05, mix[298], Tolerance);
        Assert.Near(0.0, mix[299], Tolerance);
    }

    [Case]
    public static void A_clip_the_Asset_Service_released_cannot_be_played()
    {
        var content = new Content();
        content.Assets.Load(content.Beep);
        content.Settle();
        var clip = content.Clip(content.Beep);

        content.Assets.Unload(content.Beep);
        content.Settle();

        Assert.True(clip.IsReleased);
        using var rig = new Rig();
        Assert.Throws<InvalidOperationException>(() => rig.Service.Play(clip));
    }
}
