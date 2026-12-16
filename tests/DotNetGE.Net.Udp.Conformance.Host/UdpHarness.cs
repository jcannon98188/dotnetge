using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using DotNetGE.Conformance.Net;
using DotNetGE.Net;

namespace DotNetGE.Net.Udp.Conformance.Host;

/// <summary>
/// Wires the UDP Transport to the Conformance Suite over real sockets on the loopback interface, with a network that loses a tenth of the datagrams it is
/// given (the Transport's own simulation, a fixed seed), so the thin reliability layer has to do its work: a UDP Transport that only passes on a clean
/// network proves nothing. A socket Transport has no virtual clock, so <see cref="Pump"/> polls the Transports in real time.
/// </summary>
internal sealed class UdpHarness : ITransportHarness
{
    // How long nothing may be going on before the network counts as settled: a datagram on the loopback interface arrives within microseconds.
    private static readonly TimeSpan s_quiet = TimeSpan.FromMilliseconds(120);

    private readonly List<UdpTransport> _transports = [];
    private int _created;

    public string UnusedAddress => "udp://127.0.0.1:" + FreePort();

    public ITransport CreateTransport()
    {
        var transport = new UdpTransport(new UdpTransportOptions
        {
            ConnectTimeout = TimeSpan.FromSeconds(2),
            ConnectRetryInterval = TimeSpan.FromMilliseconds(100),
            RetransmitInterval = TimeSpan.FromMilliseconds(40),
            SimulatedLossRate = 0.1,
            SimulatedSeed = 7 + ++_created,
        });
        _transports.Add(transport);
        return transport;
    }

    public string NewAddress() => "udp://127.0.0.1:" + FreePort();

    public void Pump(TimeSpan duration)
    {
        var clock = Stopwatch.StartNew();
        if (duration < TimeSpan.FromSeconds(1))
        {
            do
            {
                PollAll();
                Thread.Sleep(1);
            }
            while (clock.Elapsed < duration);
            return;
        }

        var quietSince = TimeSpan.MinValue;
        while (clock.Elapsed < duration)
        {
            if (PollAll())
            {
                quietSince = TimeSpan.MinValue;
            }
            else if (quietSince == TimeSpan.MinValue)
            {
                quietSince = clock.Elapsed;
            }
            else if (clock.Elapsed - quietSince >= s_quiet)
            {
                return;
            }

            Thread.Sleep(1);
        }
    }

    public void Dispose()
    {
        foreach (var transport in _transports)
        {
            transport.Dispose();
        }
    }

    private bool PollAll()
    {
        var busy = false;
        foreach (var transport in _transports)
        {
            busy |= transport.Poll();
        }

        return busy;
    }

    private static int FreePort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }
}
