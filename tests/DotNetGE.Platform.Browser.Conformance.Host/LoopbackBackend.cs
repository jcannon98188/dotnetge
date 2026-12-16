using System;
using System.Collections.Generic;
using DotNetGE.Hosting;

namespace DotNetGE.Platform.Browser.Conformance.Host;

/// <summary>
/// A managed stand-in for the JavaScript Worker Host: it decodes each Frame's command message with the wire codec, keeps both Storage Areas in memory
/// (a write replaces the whole blob in one step, a failed write changes nothing) and answers Storage commands at once, re-entering the layer from
/// inside its command sink exactly as the JavaScript memory storage does.
/// </summary>
internal sealed class LoopbackBackend : IHostBackend
{
    private readonly Dictionary<(StorageArea Area, string Name), byte[]> _storage = [];
    private readonly List<PlatformCommand> _decoded = [];
    private BrowserPlatformLayer? _layer;
    private bool _failNextWrite;

    public void Attach(BrowserPlatformLayer layer)
    {
        _layer = layer;
        layer.CommandSink = Apply;
    }

    public byte[]? Peek(StorageArea area, string name) => _storage.TryGetValue((area, name), out var bytes) ? (byte[])bytes.Clone() : null;

    public void FailNextWrite() => _failNextWrite = true;

    public void Dispose()
    {
    }

    private void Apply(byte[] message)
    {
        _decoded.Clear();
        if (!PlatformCommandCodec.TryDecode(message, _decoded))
        {
            throw new InvalidOperationException("The layer produced a command message its own codec rejects.");
        }

        foreach (var command in _decoded.ToArray())
        {
            switch (command.Kind)
            {
                case PlatformCommandKind.StorageWrite:
                    var status = StorageStatus.Ok;
                    if (_failNextWrite)
                    {
                        _failNextWrite = false;
                        status = StorageStatus.Failed;
                    }
                    else
                    {
                        _storage[(command.Area, command.Text!)] = command.Data.ToArray();
                    }

                    _layer!.CompleteStorageWrite(command.Id, status);
                    break;
                case PlatformCommandKind.StorageRead:
                    if (_storage.TryGetValue((command.Area, command.Text!), out var bytes))
                    {
                        _layer!.CompleteStorageRead(command.Id, StorageStatus.Ok, bytes);
                    }
                    else
                    {
                        _layer!.CompleteStorageRead(command.Id, StorageStatus.NotFound, []);
                    }

                    break;
            }
        }
    }
}
