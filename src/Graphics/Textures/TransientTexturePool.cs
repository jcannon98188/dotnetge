using System;
using System.Collections.Generic;
using DotNetGE.Rhi;

namespace DotNetGE.Graphics;

/// <summary>
/// The pool of render targets that live for part of a frame (ADR 0010): the depth buffer of a camera's pass, the shadow map of a light. A renderer rents a texture for the pass, returns it when it has
/// recorded the pass, and the pool hands the same texture to the next renter of the same size, format and usage, so a frame does not make and destroy textures. A texture nobody has rented for a
/// number of frames is destroyed at <see cref="EndFrame"/>. The Graphics Service owns one pool; renderers share it.
/// </summary>
[UnstableApi]
public sealed class TransientTexturePool : IDisposable
{
    private readonly Device _device;
    private readonly int _framesBeforeEviction;
    private readonly List<Entry> _entries = [];
    private long _frame;
    private bool _disposed;

    /// <summary>Makes a pool on <paramref name="device"/> that destroys a texture after it has gone <paramref name="framesBeforeEviction"/> frames unrented.</summary>
    public TransientTexturePool(Device device, int framesBeforeEviction = 8)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentOutOfRangeException.ThrowIfNegative(framesBeforeEviction);
        _device = device;
        _framesBeforeEviction = framesBeforeEviction;
    }

    /// <summary>How many textures the pool holds, rented or not.</summary>
    public int Count => _entries.Count;

    /// <summary>How many of them are rented out.</summary>
    public int RentedCount
    {
        get
        {
            var rented = 0;
            foreach (var entry in _entries)
            {
                rented += entry.Rented ? 1 : 0;
            }

            return rented;
        }
    }

    /// <summary>Rents a texture of the given description: a free one of the same size, format and usage if the pool has it, a new one otherwise. Its contents are whatever the last renter left.</summary>
    public TextureHandle Rent(uint width, uint height, TextureFormat format, TextureUsage usage, string? label = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        foreach (var entry in _entries)
        {
            if (!entry.Rented && entry.Width == width && entry.Height == height && entry.Format == format && entry.Usage == usage)
            {
                entry.Rented = true;
                entry.LastUsed = _frame;
                return entry.Texture;
            }
        }

        var texture = _device.CreateTexture(new TextureDescriptor(width, height, format, usage, Label: label));
        _entries.Add(new Entry(texture, width, height, format, usage) { Rented = true, LastUsed = _frame });
        return texture;
    }

    /// <summary>Gives a rented texture back so another renter can have it.</summary>
    public void Return(TextureHandle texture)
    {
        foreach (var entry in _entries)
        {
            if (entry.Texture == texture)
            {
                if (!entry.Rented)
                {
                    throw new InvalidOperationException("The texture was not rented from the pool, or was already returned.");
                }

                entry.Rented = false;
                entry.LastUsed = _frame;
                return;
            }
        }

        throw new InvalidOperationException("The texture does not belong to the pool.");
    }

    /// <summary>Ends a frame: destroys every unrented texture that has gone more than the configured number of frames unused.</summary>
    public void EndFrame()
    {
        _frame++;
        for (var i = _entries.Count - 1; i >= 0; i--)
        {
            var entry = _entries[i];
            if (!entry.Rented && _frame - entry.LastUsed > _framesBeforeEviction)
            {
                _device.Destroy(entry.Texture);
                _entries.RemoveAt(i);
            }
        }
    }

    /// <summary>Destroys every texture of the pool, rented or not.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var entry in _entries)
        {
            _device.Destroy(entry.Texture);
        }

        _entries.Clear();
    }

    private sealed class Entry(TextureHandle texture, uint width, uint height, TextureFormat format, TextureUsage usage)
    {
        public TextureHandle Texture { get; } = texture;

        public uint Width { get; } = width;

        public uint Height { get; } = height;

        public TextureFormat Format { get; } = format;

        public TextureUsage Usage { get; } = usage;

        public bool Rented { get; set; }

        public long LastUsed { get; set; }
    }
}
