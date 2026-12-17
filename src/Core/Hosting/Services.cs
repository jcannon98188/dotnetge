using System;
using System.Collections.Generic;

namespace DotNetGE.Hosting;

/// <summary>
/// The Services of a Game: engine facilities such as time, input, graphics or assets, owned by the Game and shared by every World, which Systems
/// reach through the Game rather than through static access (glossary: Service). A Service is registered once by its type; lookups need no reflection.
/// </summary>
public sealed class Services
{
    private readonly Dictionary<Type, object> _byType = [];
    private readonly List<IRenderBoundary> _boundaries = [];

    /// <summary>Registers <paramref name="service"/> under <typeparamref name="T"/>.</summary>
    /// <exception cref="InvalidOperationException">A Service of that type is already registered.</exception>
    public void Add<T>(T service)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(service);
        if (!_byType.TryAdd(typeof(T), service))
        {
            throw new InvalidOperationException($"A Service of type {typeof(T)} is already registered.");
        }

        if (service is IRenderBoundary boundary && !_boundaries.Contains(boundary))
        {
            _boundaries.Add(boundary);
        }
    }

    /// <summary>
    /// Registers <paramref name="service"/> under <typeparamref name="T"/>, in place of the one registered there if any: for a Service the game swaps while it runs, such as
    /// the Audio Service a Launcher attaches once its Platform Layer is up. Systems fetch Services by type every time they run, so the next one to run gets the new one.
    /// </summary>
    public void Replace<T>(T service)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(service);
        if (_byType.TryGetValue(typeof(T), out var old) && old is IRenderBoundary oldBoundary)
        {
            _boundaries.Remove(oldBoundary);
        }

        _byType[typeof(T)] = service;
        if (service is IRenderBoundary boundary && !_boundaries.Contains(boundary))
        {
            _boundaries.Add(boundary);
        }
    }

    /// <summary>The registered Services that act at the edges of the Render Phase, in registration order.</summary>
    internal IReadOnlyList<IRenderBoundary> RenderBoundaries => _boundaries;

    /// <summary>The Service registered as <typeparamref name="T"/>.</summary>
    /// <exception cref="InvalidOperationException">No such Service is registered.</exception>
    public T Get<T>()
        where T : class =>
        TryGet<T>(out var service) ? service : throw new InvalidOperationException($"No Service of type {typeof(T)} is registered.");

    /// <summary>Looks up the Service registered as <typeparamref name="T"/>.</summary>
    public bool TryGet<T>(out T service)
        where T : class
    {
        if (_byType.TryGetValue(typeof(T), out var found))
        {
            service = (T)found;
            return true;
        }

        service = null!;
        return false;
    }
}
