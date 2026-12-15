namespace DotNetGE.Rhi;

/// <summary>
/// Creates a <see cref="Device"/> over a Backend. This is the one place the Stable <see cref="Device"/> API meets the Unstable
/// Backend SPI (ADR 0030), so it is the Unstable entry point: a game gets its Device from the engine, and only a Backend host
/// or a test constructs one directly.
/// </summary>
[UnstableApi]
public static class DeviceFactory
{
    /// <summary>Creates the Device over <paramref name="backend"/>.</summary>
    public static Device Create(IBackend backend, DeviceOptions? options = null) => new(backend, options);
}
