using System;
using System.Numerics;
using DotNetGE.Ecs;

namespace DotNetGE.Graphics;

/// <summary>How a <see cref="Camera"/> projects the world onto the screen.</summary>
[UnstableApi]
public enum CameraProjection : byte
{
    /// <summary>Perspective: things shrink with distance. Set by <see cref="Camera.VerticalFov"/>.</summary>
    Perspective = 0,

    /// <summary>Orthographic: no foreshortening, the usual choice for 2D. Set by <see cref="Camera.OrthographicSize"/>.</summary>
    Orthographic = 1,
}

/// <summary>Switches on a <see cref="Camera"/>.</summary>
[Flags]
[UnstableApi]
public enum CameraFlags : byte
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>The camera clears the part of the target it draws into to <see cref="Camera.ClearColor"/> before drawing; without it the camera draws over what an earlier camera left.</summary>
    ClearsColor = 1,
}

/// <summary>
/// A Camera is a Component on an Entity that also has a <see cref="DotNetGE.Transforms.WorldTransform"/> (ADR 0010): the Entity's Transform is where the camera is and which
/// way it looks, down its own -Z with +Y up. Cameras draw in increasing <see cref="Order"/>, each into its own <see cref="ViewportX"/> rectangle of the target and showing only
/// the layers in its <see cref="LayerMask"/>. A default value is not a usable camera (its planes are zero): make one with <see cref="Perspective"/> or <see cref="Orthographic"/>.
/// </summary>
[Component]
[UnstableApi]
public partial struct Camera
{
    /// <summary>Perspective or orthographic.</summary>
    public CameraProjection Projection;

    /// <summary>What the camera does.</summary>
    public CameraFlags Flags;

    /// <summary>For a perspective camera: the full vertical field of view in radians.</summary>
    public float VerticalFov;

    /// <summary>For an orthographic camera: half the height of what it sees, in world units. The width follows from the aspect ratio of its viewport.</summary>
    public float OrthographicSize;

    /// <summary>The distance in front of the camera at which depth is 0. For an orthographic camera it may be negative, so things level with or behind the camera are still drawn.</summary>
    public float NearPlane;

    /// <summary>The distance in front of the camera at which depth is 1.</summary>
    public float FarPlane;

    /// <summary>The left edge of the camera's viewport as a fraction of the target's width.</summary>
    public float ViewportX;

    /// <summary>The top edge of the camera's viewport as a fraction of the target's height, measured down from the top.</summary>
    public float ViewportY;

    /// <summary>The width of the camera's viewport as a fraction of the target's width.</summary>
    public float ViewportWidth;

    /// <summary>The height of the camera's viewport as a fraction of the target's height.</summary>
    public float ViewportHeight;

    /// <summary>Cameras draw in increasing order; a camera with a higher order draws over a lower one.</summary>
    public int Order;

    /// <summary>The layers this camera shows: bit <c>n</c> shows render layer <c>n</c>. A new camera shows all 32.</summary>
    public uint LayerMask;

    /// <summary>The color the viewport is cleared to when <see cref="CameraFlags.ClearsColor"/> is set, as non-premultiplied red, green, blue and alpha.</summary>
    public Vector4 ClearColor;

    /// <summary>
    /// The exposure of the 3D Renderer's tone mapping in stops (ADR 0037): the scene's light is scaled by 2 to the power of this value before the tone-mapping curve is applied, so 0 (the default) leaves it as
    /// the lights made it, 1 doubles it and -1 halves it. The 2D Renderer ignores it.
    /// </summary>
    public float ExposureStops;

    /// <summary>A perspective camera over the whole target that shows every layer and clears it to black.</summary>
    /// <param name="verticalFov">The full vertical field of view in radians, between 0 and pi.</param>
    /// <param name="nearPlane">The near distance, above 0.</param>
    /// <param name="farPlane">The far distance, above <paramref name="nearPlane"/>.</param>
    public static Camera Perspective(float verticalFov, float nearPlane = 0.1f, float farPlane = 1000f) => new()
    {
        Projection = CameraProjection.Perspective,
        Flags = CameraFlags.ClearsColor,
        VerticalFov = verticalFov,
        NearPlane = nearPlane,
        FarPlane = farPlane,
        ViewportWidth = 1,
        ViewportHeight = 1,
        LayerMask = uint.MaxValue,
        ClearColor = new Vector4(0, 0, 0, 1),
    };

    /// <summary>An orthographic camera over the whole target that shows every layer and clears it to black.</summary>
    /// <param name="size">Half the height of the view in world units.</param>
    /// <param name="nearPlane">The near distance; the default reaches 1000 units behind the camera so a 2D scene at the camera's own depth is drawn.</param>
    /// <param name="farPlane">The far distance.</param>
    public static Camera Orthographic(float size, float nearPlane = -1000f, float farPlane = 1000f) => new()
    {
        Projection = CameraProjection.Orthographic,
        Flags = CameraFlags.ClearsColor,
        OrthographicSize = size,
        NearPlane = nearPlane,
        FarPlane = farPlane,
        ViewportWidth = 1,
        ViewportHeight = 1,
        LayerMask = uint.MaxValue,
        ClearColor = new Vector4(0, 0, 0, 1),
    };
}
