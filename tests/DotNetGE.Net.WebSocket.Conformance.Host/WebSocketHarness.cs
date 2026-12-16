using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using DotNetGE.Conformance.Net;
using DotNetGE.Net;

namespace DotNetGE.Net.WebSocket.Conformance.Host;

/// <summary>
/// Wires the WebSocket Transport to the Conformance Suite over real TCP sockets on the loopback interface. A WebSocket Transport does its work on the thread
/// pool, so <see cref="Pump"/> only waits: until nothing has happened on any of the Transports for a moment (a packet on the loopback interface arrives within
/// microseconds), or for as long as it was asked to when that is short.
/// </summary>
internal sealed class WebSocketHarness : ITransportHarness
{
    private static readonly TimeSpan s_quiet = TimeSpan.FromMilliseconds(250);

    private readonly List<WebSocketTransport> _transports = [];

    public string UnusedAddress => "ws://127.0.0.1:" + FreePort() + "/";

    public ITransport CreateTransport()
    {
        var transport = new WebSocketTransport(new WebSocketTransportOptions { ConnectTimeout = TimeSpan.FromSeconds(5) });
        _transports.Add(transport);
        return transport;
    }

    public string NewAddress() => "ws://127.0.0.1:" + FreePort() + "/game";

    public void Pump(TimeSpan duration)
    {
        var clock = Stopwatch.StartNew();
        if (duration < TimeSpan.FromSeconds(1))
        {
            Thread.Sleep(duration);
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

            Thread.Sleep(5);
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
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }
}
