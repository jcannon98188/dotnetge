using System;
using System.Collections.Generic;

namespace DotNetGE.Graphics;

/// <summary>A camera a Renderer is given for a frame: its <see cref="Camera"/> Component and the Entity it belongs to, which orders cameras of the same <see cref="Camera.Order"/>.</summary>
[UnstableApi]
public interface ICameraInput
{
    /// <summary>The Camera Component.</summary>
    Camera Camera { get; }

    /// <summary>The Entity's value.</summary>
    ulong Entity { get; }
}

/// <summary>
/// The order the Renderers draw their cameras in (ADR 0010), shared by the 2D, 3D and Particle Renderers so none of them can drift from the others: ascending <see cref="Camera.Order"/>, then
/// ascending Entity, and a camera whose viewport is empty is not drawn at all.
/// </summary>
[UnstableApi]
public static class CameraOrder
{
    /// <summary>
    /// Replaces the contents of <paramref name="sorted"/> with the cameras of <paramref name="cameras"/> that have a viewport, in drawing order. It allocates nothing once <paramref name="sorted"/>
    /// has grown to the number of cameras: an insertion sort, because cameras are few.
    /// </summary>
    /// <typeparam name="T">The Renderer's camera input type.</typeparam>
    /// <param name="cameras">The cameras the caller supplied, in any order.</param>
    /// <param name="sorted">The list to fill, kept by the Renderer between frames.</param>
    public static void Collect<T>(ReadOnlySpan<T> cameras, List<T> sorted)
        where T : struct, ICameraInput
    {
        ArgumentNullException.ThrowIfNull(sorted);
        sorted.Clear();
        foreach (var camera in cameras)
        {
            if (camera.Camera.ViewportWidth > 0 && camera.Camera.ViewportHeight > 0)
            {
                sorted.Add(camera);
            }
        }

        for (var i = 1; i < sorted.Count; i++)
        {
            var item = sorted[i];
            var j = i - 1;
            while (j >= 0 && Compare(sorted[j], item) > 0)
            {
                sorted[j + 1] = sorted[j];
                j--;
            }

            sorted[j + 1] = item;
        }
    }

    private static int Compare<T>(in T a, in T b)
        where T : struct, ICameraInput
    {
        var order = a.Camera.Order.CompareTo(b.Camera.Order);
        return order != 0 ? order : a.Entity.CompareTo(b.Entity);
    }
}
