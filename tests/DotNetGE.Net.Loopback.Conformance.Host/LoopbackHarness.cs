using System;
using DotNetGE.Conformance.Net;
using DotNetGE.Net;

namespace DotNetGE.Net.Loopback.Conformance.Host;

/// <summary>
/// Wires the loopback Transport to the Conformance Suite over a hostile network: packets take 30 ms plus up to 40 ms of jitter, a sixth of them are lost,
/// and a fifth are held back so later ones overtake them. A loopback that only passes on a clean network proves nothing, so the suite runs on this one.
/// </summary>
internal sealed class LoopbackHarness : ITransportHarness
{
    private readonly LoopbackNetwork _network = new(
        new LoopbackOptions
        {
            Latency = TimeSpan.FromMilliseconds(30),
            Jitter = TimeSpan.FromMilliseconds(40),
            LossRate = 0.16,
            ReorderRate = 0.2,
        },
        seed: 7);

    private int _addresses;

    public string UnusedAddress => "loopback://nobody-home";

    public ITransport CreateTransport() => _network.CreateTransport();

    public string NewAddress() => "loopback://" + ++_addresses;

    public void Pump(TimeSpan duration) => _network.Advance(duration);

    public void Dispose()
    {
    }
}
