using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using DotNetGE.Graphics;

namespace DotNetGE.Renderer2D;

/// <summary>
/// One light as the renderer sees it, already placed in the world: the Render System makes one per Entity that has a <see cref="Light2D"/> and a world Transform.
/// </summary>
/// <param name="Entity">The Entity's value.</param>
/// <param name="Position">The light's position in the world's XY plane.</param>
/// <param name="Direction">The way a spot light points; it is normalised when the lights are packed, and a zero direction means +X.</param>
/// <param name="Color">The light's colour, linear red, green and blue.</param>
/// <param name="Intensity">The colour is multiplied by this.</param>
/// <param name="Radius">The distance in world units at which the light has faded to nothing.</param>
/// <param name="InnerAngle">For a spot light, the half-angle in radians inside which it is at full strength.</param>
/// <param name="OuterAngle">For a spot light, the half-angle in radians outside which it gives no light.</param>
/// <param name="Kind">Point or spot.</param>
/// <param name="CastsShadows">Whether the hulls of the frame block this light.</param>
[UnstableApi]
public readonly record struct LightCandidate(
    ulong Entity, Vector2 Position, Vector2 Direction, Vector3 Color, float Intensity, float Radius, float InnerAngle, float OuterAngle, LightKind Kind, bool CastsShadows);

/// <summary>What the GPU reads for one light, 48 bytes: position and direction, the colour with the intensity folded in and the radius as its fourth number, and the cone.</summary>
[UnstableApi]
[StructLayout(LayoutKind.Sequential)]
public struct LightInstance
{
    /// <summary>The size in bytes, which the shader's structure and the buffer's stride agree on.</summary>
    public const int Size = 48;

    /// <summary>The position in the world.</summary>
    public Vector2 Position;

    /// <summary>The unit direction of a spot light.</summary>
    public Vector2 Direction;

    /// <summary>Red, green and blue multiplied by the intensity, then the radius.</summary>
    public Vector4 ColorRadius;

    /// <summary>The cosine of the inner and of the outer half-angle, then 1 for a spot light and 0 for a point light, then 1 if the light casts shadows and 0 if not.</summary>
    public Vector4 Cone;
}

/// <summary>What the GPU reads for one hull, 8 bytes: where its edges start in the edge list and how many there are.</summary>
[UnstableApi]
[StructLayout(LayoutKind.Sequential)]
public struct HullInstance
{
    /// <summary>The size in bytes.</summary>
    public const int Size = 8;

    /// <summary>The index of the hull's first edge.</summary>
    public uint FirstEdge;

    /// <summary>How many edges the hull has.</summary>
    public uint EdgeCount;
}

/// <summary>
/// The lighting of one frame for the 2D Renderer (ADR 0010): the ambient colour, the lights and the light hulls, all in world space. Handing one to <see cref="SpriteRenderer"/> with the
/// sprites lights every sprite and tile of the frame: its colour is multiplied by the ambient colour plus the light each light adds. The Render System fills one each frame from the lights and
/// shadow casters of the World.
/// </summary>
[UnstableApi]
public sealed class SpriteLighting
{
    /// <summary>The smallest distance between the cosines of the inner and the outer cone, so that a cone with equal angles does not divide by zero in the shader.</summary>
    internal const float MinimumConeWidth = 1e-4f;

    /// <summary>The colour every fragment is lit with before any light is added, linear red, green and blue.</summary>
    public Vector3 Ambient { get; set; }

    /// <summary>The lights of the frame.</summary>
    public List<LightCandidate> Lights { get; } = [];

    /// <summary>The hulls the lights that cast shadows are blocked by, in world space.</summary>
    public List<LightHull> Hulls { get; } = [];

    /// <summary>Takes away every light and hull and sets the ambient colour to black.</summary>
    public void Clear()
    {
        Ambient = Vector3.Zero;
        Lights.Clear();
        Hulls.Clear();
    }

    /// <summary>
    /// Makes what the GPU reads: <paramref name="lights"/>, <paramref name="hulls"/> and <paramref name="edges"/> (each the hull's edges one after another, as start x, start y, end x, end y) are
    /// cleared and filled. A light with no radius, no intensity or a position or colour that is not finite lights nothing and is left out.
    /// </summary>
    public void Pack(List<LightInstance> lights, List<HullInstance> hulls, List<Vector4> edges)
    {
        ArgumentNullException.ThrowIfNull(lights);
        ArgumentNullException.ThrowIfNull(hulls);
        ArgumentNullException.ThrowIfNull(edges);
        lights.Clear();
        hulls.Clear();
        edges.Clear();
        foreach (var light in Lights)
        {
            if (TryPack(light, out var instance))
            {
                lights.Add(instance);
            }
        }

        foreach (var hull in Hulls)
        {
            hulls.Add(new HullInstance { FirstEdge = (uint)edges.Count, EdgeCount = (uint)hull.Edges.Count });
            foreach (var edge in hull.Edges)
            {
                edges.Add(new Vector4(edge.A.X, edge.A.Y, edge.B.X, edge.B.Y));
            }
        }
    }

    private static bool TryPack(in LightCandidate light, out LightInstance instance)
    {
        instance = default;
        var scale = light.Intensity;
        var color = light.Color * scale;
        if (!(light.Radius > 0f) || !float.IsFinite(light.Radius) || !(scale > 0f) || !float.IsFinite(color.X + color.Y + color.Z)
            || !float.IsFinite(light.Position.X + light.Position.Y))
        {
            return false;
        }

        var spot = light.Kind == LightKind.Spot;
        var direction = light.Direction;
        var length = direction.Length();
        direction = length > 0f && float.IsFinite(length) ? direction / length : Vector2.UnitX;
        var cosInner = 1f;
        var cosOuter = -1f;
        if (spot)
        {
            var outer = Math.Clamp(light.OuterAngle, 0f, MathF.PI);
            var inner = Math.Clamp(light.InnerAngle, 0f, outer);
            cosOuter = MathF.Cos(outer);
            cosInner = MathF.Max(MathF.Cos(inner), cosOuter + MinimumConeWidth);
        }

        instance = new LightInstance
        {
            Position = light.Position,
            Direction = direction,
            ColorRadius = new Vector4(color, light.Radius),
            Cone = new Vector4(cosInner, cosOuter, spot ? 1f : 0f, light.CastsShadows ? 1f : 0f),
        };
        return true;
    }
}
